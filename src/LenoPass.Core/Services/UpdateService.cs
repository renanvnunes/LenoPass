using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace LenoPass.Services;

/// <summary>Uma versão mais nova publicada nos Releases do GitHub.</summary>
public sealed record UpdateInfo(Version Version, string PageUrl, string AssetName, string AssetUrl, string? ChecksumsUrl);

/// <summary>Resultado de uma busca: <see cref="Update"/> é null quando já está na última versão ou houve erro.</summary>
public sealed record UpdateCheck(UpdateInfo? Update, string? Error);

/// <summary>
/// Busca e instala novas versões a partir dos Releases do GitHub (mesmo modelo do LenoShot): instalador
/// no Windows, .deb no Linux. O pacote só é executado depois de conferir o SHA-256 contra o SHA256SUMS
/// do próprio release, e só é baixado de endereços do repositório do app.
/// </summary>
public static class UpdateService
{
    private const string Repo = "renanvnunes/LenoPass";
    private const string DownloadPrefix = $"https://github.com/{Repo}/releases/download/";
    private const string LinuxInstallDir = "/usr/lib/LenoPass/";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    static UpdateService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("LenoPass-updater");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    /// <summary>Só o app desktop se atualiza por aqui (o Android terá o próprio caminho).</summary>
    public static bool IsSupported => OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    /// <summary>Nova versão encontrada na última busca (null se nenhuma).</summary>
    public static UpdateInfo? Available { get; private set; }

    /// <summary>Disparado (na thread da interface) quando <see cref="Available"/> muda.</summary>
    public static event Action? AvailableChanged;

    public static Version CurrentVersion =>
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version is { } v
            ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0))
            : new Version(0, 0, 0);

    public static async Task<UpdateCheck> CheckAsync(AppSettings settings)
    {
        try
        {
            var json = await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest");
            var release = JsonSerializer.Deserialize(json, UpdateJsonContext.Default.ReleaseDto);

            settings.LastUpdateCheck = DateTime.UtcNow;
            settings.Save();

            if (release is null || !Version.TryParse(release.Tag.TrimStart('v', 'V'), out var version))
                return new UpdateCheck(null, "Resposta inesperada do GitHub");
            if (version <= CurrentVersion)
            {
                SetAvailable(null);
                return new UpdateCheck(null, null);
            }

            // O pacote certo para este sistema: instalador no Windows, .deb no Linux
            var suffix = OperatingSystem.IsWindows() ? "-setup.exe" : ".deb";
            var asset = release.Assets.FirstOrDefault(a => a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                                                           && a.Url.StartsWith(DownloadPrefix, StringComparison.Ordinal));
            if (asset is null)
                return new UpdateCheck(null, $"A versão {version} não tem pacote para este sistema");

            var sums = release.Assets.FirstOrDefault(a => a.Name == "SHA256SUMS" && a.Url.StartsWith(DownloadPrefix, StringComparison.Ordinal));
            var update = new UpdateInfo(version, release.PageUrl, Path.GetFileName(asset.Name), asset.Url, sums?.Url);
            SetAvailable(update);
            return new UpdateCheck(update, null);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return new UpdateCheck(null, "Nenhum release publicado ainda");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LenoPass] falha ao buscar atualização: {ex.Message}");
            return new UpdateCheck(null, "Não foi possível consultar o GitHub");
        }
    }

    /// <summary>
    /// Busca em segundo plano no máximo uma vez a cada 24 h (se a opção estiver ligada). Não instala
    /// sozinho: o app mostra o aviso e o usuário escolhe a hora, para não fechar o cofre no meio do uso.
    /// </summary>
    public static async Task AutoCheckAsync(AppSettings settings)
    {
        if (!IsSupported || !settings.AutoUpdate || DateTime.UtcNow - settings.LastUpdateCheck < CheckInterval)
            return;
        await CheckAsync(settings);
    }

    /// <summary>Baixa, confere e instala. Devolve uma mensagem de erro, ou null se deu certo (o app fecha e reabre).</summary>
    public static async Task<string?> InstallAsync(UpdateInfo update)
    {
        try
        {
            if (update.ChecksumsUrl is null)
                return "O release não tem SHA256SUMS; instalação recusada";
            if (OperatingSystem.IsLinux() && !IsSystemInstall)
            {
                OpenUrl(update.PageUrl);
                return "Esta cópia não veio do .deb; abri a página do release para baixar";
            }

            var dir = Path.Combine(Path.GetTempPath(), $"LenoPass-update-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, update.AssetName);

            await using (var src = await Http.GetStreamAsync(update.AssetUrl))
            await using (var dst = File.Create(file))
                await src.CopyToAsync(dst);

            var expected = (await Http.GetStringAsync(update.ChecksumsUrl))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(l => l.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .FirstOrDefault(p => p.Length == 2 && p[1].TrimStart('*') == update.AssetName)?[0];

            await using (var stream = File.OpenRead(file))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream));
                if (expected is null || !actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                {
                    Directory.Delete(dir, true);
                    return "O arquivo baixado não confere com o SHA256SUMS; instalação cancelada";
                }
            }

            return OperatingSystem.IsWindows() ? InstallWindows(file) : await InstallLinuxAsync(file);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LenoPass] falha ao atualizar: {ex}");
            return "Não foi possível baixar a atualização";
        }
    }

    /// <summary>Instalado pelo .deb (em /usr/lib/LenoPass), e não rodando de uma pasta de build.</summary>
    private static bool IsSystemInstall =>
        Environment.ProcessPath?.StartsWith(LinuxInstallDir, StringComparison.Ordinal) == true;

    private static string? InstallWindows(string setup)
    {
        // O instalador fecha este app (Restart Manager), troca os arquivos e abre o app de novo
        Process.Start(new ProcessStartInfo(setup, "/SILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = false });
        Shutdown();
        return null;
    }

    private static async Task<string?> InstallLinuxAsync(string deb)
    {
        // pkexec mostra o diálogo de senha do sistema
        using var apt = Process.Start(new ProcessStartInfo("pkexec") { ArgumentList = { "apt-get", "install", "-y", deb } });
        if (apt is null)
            return "Não foi possível iniciar a instalação";
        await apt.WaitForExitAsync();
        if (apt.ExitCode != 0)
            return "A instalação foi cancelada ou falhou";

        // Reabre o app já atualizado depois que este processo sair
        Process.Start(new ProcessStartInfo("sh") { ArgumentList = { "-c", "sleep 1; exec /usr/bin/LenoPass" } });
        Shutdown();
        return null;
    }

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(OperatingSystem.IsWindows()
                ? new ProcessStartInfo(url) { UseShellExecute = true }
                : new ProcessStartInfo("xdg-open") { ArgumentList = { url } });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LenoPass] não abriu {url}: {ex.Message}");
        }
    }

    private static void SetAvailable(UpdateInfo? update)
    {
        Available = update;
        Dispatcher.UIThread.Post(() => AvailableChanged?.Invoke());
    }

    private static void Shutdown() => Dispatcher.UIThread.Post(() =>
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    });

    internal sealed class ReleaseDto
    {
        [JsonPropertyName("tag_name")] public string Tag { get; set; } = "";
        [JsonPropertyName("html_url")] public string PageUrl { get; set; } = "";
        [JsonPropertyName("assets")] public List<AssetDto> Assets { get; set; } = [];
    }

    internal sealed class AssetDto
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("browser_download_url")] public string Url { get; set; } = "";
    }
}

// Geração de código do System.Text.Json (Native AOT não usa reflexão)
[JsonSerializable(typeof(UpdateService.ReleaseDto))]
internal sealed partial class UpdateJsonContext : JsonSerializerContext;
