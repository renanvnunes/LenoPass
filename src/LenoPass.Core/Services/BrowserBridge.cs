using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;

namespace LenoPass.Services;

/// <summary>
/// Atende a extensão do navegador num socket privado do usuário (a extensão fala com o NativeHost, que repassa
/// para cá). Só responde a extensões pareadas: o pareamento é confirmado no app, com o código mostrado nas duas
/// pontas, e a chave fica guardada só como hash. Senhas só saem com o cofre desbloqueado.
/// </summary>
public sealed class BrowserBridge : IDisposable
{
    public static string SocketPath => Path.Combine(SingleInstance.RuntimeDir, "LenoPass-browser.sock");

    private const int MaxLineBytes = 64 * 1024;
    private const int MaxResults = 30;

    private readonly AppSettings _settings;
    private readonly Func<VaultSession?> _session;
    private readonly Func<string, string, Task<bool>> _confirmPairing;
    private readonly Action _show;
    private readonly Action _vaultChanged;
    private readonly Socket _server;
    private readonly CancellationTokenSource _cts = new();
    private bool _pairing;

    /// <param name="confirmPairing">Pergunta ao usuário (navegador, código) e devolve se ele permitiu.</param>
    /// <param name="vaultChanged">Um login foi salvo pela extensão: a lista do app precisa ser atualizada.</param>
    public BrowserBridge(AppSettings settings, Func<VaultSession?> session,
        Func<string, string, Task<bool>> confirmPairing, Action show, Action vaultChanged)
    {
        _vaultChanged = vaultChanged;
        _settings = settings;
        _session = session;
        _confirmPairing = confirmPairing;
        _show = show;

        var path = SocketPath;
        try { File.Delete(path); } catch { /* órfão de uma execução anterior */ }
        _server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _server.Bind(new UnixDomainSocketEndPoint(path));
        if (!OperatingSystem.IsWindows())
            try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { /* ignorado */ }
        _server.Listen(8);
        _ = AcceptLoop(_cts.Token);
    }

    private async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await _server.AcceptAsync(ct);
                _ = Serve(client, ct); // um pareamento esperando o usuário não trava os outros pedidos
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { /* segue ouvindo */ }
        }
    }

    private async Task Serve(Socket client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                var line = await ReadLineAsync(client, ct);
                BrowserResponse response;
                try
                {
                    var request = line is null ? null : JsonSerializer.Deserialize(line, BrowserJsonContext.Default.BrowserRequest);
                    // O cofre e as configurações são da thread da interface
                    response = request is null
                        ? new BrowserResponse { Error = "bad_request" }
                        : await Dispatcher.UIThread.InvokeAsync(() => HandleAsync(request));
                }
                catch (JsonException)
                {
                    response = new BrowserResponse { Error = "bad_request" };
                }
                var json = JsonSerializer.Serialize(response, BrowserJsonContext.Default.BrowserResponse) + "\n";
                await client.SendAsync(Encoding.UTF8.GetBytes(json), SocketFlags.None, ct);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException or IOException) { }
        }
    }

    private static async Task<string?> ReadLineAsync(Socket client, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var data = new MemoryStream();
        while (data.Length < MaxLineBytes)
        {
            var read = await client.ReceiveAsync(buffer, SocketFlags.None, ct);
            if (read == 0) break;
            var newline = Array.IndexOf(buffer, (byte)'\n', 0, read);
            data.Write(buffer, 0, newline >= 0 ? newline : read);
            if (newline >= 0) break;
        }
        return data.Length == 0 ? null : Encoding.UTF8.GetString(data.ToArray());
    }

    private async Task<BrowserResponse> HandleAsync(BrowserRequest request)
    {
        switch (request.Type)
        {
            case "show":
                _show();
                return new BrowserResponse { Status = "ok" };
            case "pair":
                return await PairAsync(request);
        }

        if (!IsPaired(request.Key))
            return new BrowserResponse { Error = "not_paired" };

        var session = _session();
        if (request.Type == "status")
            return new BrowserResponse { Status = session is null ? "locked" : "unlocked", Email = session?.Email };
        if (session is null)
            return new BrowserResponse { Error = "locked" };

        switch (request.Type)
        {
            case "logins":
                return new BrowserResponse { Logins = FindLogins(session, request.Url, request.Query) };
            case "get":
                var entry = session.Data.Entries.FirstOrDefault(e => e.Id == request.Id);
                return entry is null
                    ? new BrowserResponse { Error = "not_found" }
                    : new BrowserResponse
                    {
                        Username = entry.Username,
                        Password = entry.Password,
                        Match = SiteMatch.Matches(entry.Url, request.Url),
                    };
            case "check":
                var (status, existing) = Classify(session, request.Url, request.Username ?? "", request.Password ?? "");
                return new BrowserResponse { Status = status, Id = existing?.Id };
            case "save":
                return await SaveAsync(session, request);
            default:
                return new BrowserResponse { Error = "bad_request" };
        }
    }

    /// <summary>O login enviado é novo, troca a senha de um que já existe ou é igual ao do cofre?</summary>
    private static (string Status, Models.VaultEntry? Entry) Classify(VaultSession session, string? url, string username, string password)
    {
        var site = session.Data.Entries.Where(e => SiteMatch.Matches(e.Url, url)).ToList();
        if (site.Any(e => e.Password == password && (username == "" || SameUser(e.Username, username))))
            return ("same", null);
        var entry = username == "" ? null : site.FirstOrDefault(e => SameUser(e.Username, username));
        return entry is null ? ("new", null) : ("update", entry);
    }

    private static bool SameUser(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private async Task<BrowserResponse> SaveAsync(VaultSession session, BrowserRequest request)
    {
        var host = FaviconService.HostOf(request.Url);
        if (host is null || string.IsNullOrEmpty(request.Password))
            return new BrowserResponse { Error = "bad_request" };
        var username = request.Username?.Trim() ?? "";

        // Aplica de novo se o cofre for recarregado (outro aparelho salvou antes)
        Action undo = () => { };
        void Apply()
        {
            var (_, existing) = Classify(session, request.Url, username, request.Password);
            existing ??= request.Id is null ? null
                : session.Data.Entries.FirstOrDefault(e => e.Id == request.Id && SiteMatch.Matches(e.Url, request.Url));
            if (existing is not null)
            {
                var (oldPassword, oldUpdated) = (existing.Password, existing.Updated);
                existing.Password = request.Password;
                existing.Updated = DateTimeOffset.UtcNow;
                undo = () => (existing.Password, existing.Updated) = (oldPassword, oldUpdated);
            }
            else
            {
                var entry = new Models.VaultEntry
                {
                    Title = host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host,
                    Url = $"https://{host}",
                    Username = username,
                    Password = request.Password,
                };
                session.Data.Entries.Add(entry);
                undo = () => session.Data.Entries.Remove(entry);
            }
        }

        try
        {
            Apply();
            try
            {
                await session.SaveAsync();
            }
            catch (ApiException e) when (e.Code == LenoPass.Api.ApiErrors.Conflict)
            {
                await session.ReloadAsync();
                Apply();
                await session.SaveAsync();
            }
        }
        catch (Exception e)
        {
            undo(); // não foi para o servidor: o app não mostra o que não está salvo
            Console.Error.WriteLine($"[LenoPass] extensão: não salvou: {e.Message}");
            return new BrowserResponse { Error = "save_failed" };
        }

        _vaultChanged();
        return new BrowserResponse { Status = "saved" };
    }

    private static List<BrowserLogin> FindLogins(VaultSession session, string? url, string? query)
    {
        query = query?.Trim();
        IEnumerable<Models.VaultEntry> found = string.IsNullOrEmpty(query)
            // Sem busca: só os logins do site da aba
            ? session.Data.Entries.Where(e => SiteMatch.Matches(e.Url, url))
            : session.Data.Entries.Where(e =>
                e.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.Username.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.Url.Contains(query, StringComparison.OrdinalIgnoreCase));

        return found
            .Select(e => new BrowserLogin
            {
                Id = e.Id,
                Title = e.DisplayTitle,
                Username = e.Username,
                Url = e.Url,
                Icon = e.Icon,
                Match = SiteMatch.Matches(e.Url, url),
            })
            .OrderByDescending(l => l.Match)
            .ThenBy(l => l.Title, StringComparer.OrdinalIgnoreCase)
            .Take(MaxResults)
            .ToList();
    }

    private async Task<BrowserResponse> PairAsync(BrowserRequest request)
    {
        if (request.Code is not { Length: 6 } code || !code.All(char.IsAsciiDigit))
            return new BrowserResponse { Error = "bad_request" };
        if (_pairing)
            return new BrowserResponse { Error = "busy" };

        _pairing = true;
        try
        {
            var browser = string.IsNullOrWhiteSpace(request.Browser) ? "Navegador" : request.Browser.Trim()[..Math.Min(40, request.Browser.Trim().Length)];
            if (!await _confirmPairing(browser, code))
                return new BrowserResponse { Error = "denied" };

            var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            _settings.BrowserKeys.Add(Hash(key));
            _settings.Save();
            return new BrowserResponse { Key = key };
        }
        finally
        {
            _pairing = false;
        }
    }

    private bool IsPaired(string? key)
    {
        if (string.IsNullOrEmpty(key)) return false;
        var hash = Encoding.ASCII.GetBytes(Hash(key));
        return _settings.BrowserKeys.Any(k => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(k), hash));
    }

    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    public void Dispose()
    {
        _cts.Cancel();
        _server.Dispose();
        try { File.Delete(SocketPath); } catch { /* ignorado */ }
    }
}
