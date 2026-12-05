using System.Net.Http;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Media.Imaging;

namespace LenoPass.Services;

/// <summary>
/// Busca o ícone de um site direto no próprio site (sem serviços de terceiros, só HTTPS) e devolve um PNG
/// pequeno em base64, que vai dentro do cofre cifrado: busca uma vez e sincroniza entre os aparelhos.
/// </summary>
public static partial class FaviconService
{
    public const int Size = 64;
    private const int MaxHtmlBytes = 512 * 1024;
    private const int MaxIconBytes = 512 * 1024;

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            ConnectTimeout = TimeSpan.FromSeconds(5),
        }) { Timeout = TimeSpan.FromSeconds(10) };
        // Alguns sites recusam clientes sem cara de navegador
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; LenoPass)");
        return http;
    }

    /// <summary>Host do site da entrada ("github.com"), aceitando endereço sem https://. Null se não parece um site.</summary>
    public static string? HostOf(string? url)
    {
        url = url?.Trim();
        if (string.IsNullOrEmpty(url)) return null;
        if (!url.Contains("://")) url = "https://" + url;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && uri.Scheme is "https" or "http" && uri.Host.Contains('.')
            ? uri.Host.ToLowerInvariant()
            : null;
    }

    /// <returns>PNG de <see cref="Size"/> px em base64, ou null se o site não tem ícone utilizável.</returns>
    public static async Task<string?> FetchAsync(string host, CancellationToken ct)
    {
        var page = new Uri($"https://{host}/");
        var candidates = new List<Uri>();
        try
        {
            var html = await GetLimitedAsync(page, MaxHtmlBytes, ct);
            if (html is not null)
                candidates.AddRange(FindIcons(System.Text.Encoding.UTF8.GetString(html), page));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // Sem página inicial: ainda tenta o /favicon.ico
        }
        candidates.Add(new Uri(page, "/favicon.ico"));

        foreach (var url in candidates.Distinct())
        {
            ct.ThrowIfCancellationRequested();
            if (url.Scheme != "https") continue;
            try
            {
                if (await GetLimitedAsync(url, MaxIconBytes, ct) is { } bytes && Shrink(bytes) is { } png)
                    return png;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
        }
        return null;
    }

    /// <summary>Lê no máximo <paramref name="limit"/> bytes; null se a resposta não é 2xx ou passa do limite.</summary>
    private static async Task<byte[]?> GetLimitedAsync(Uri url, int limit, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode || response.RequestMessage?.RequestUri?.Scheme != "https") return null;
        if (response.Content.Headers.ContentLength > limit) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > limit) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>Ícones declarados no HTML, do melhor para o pior (apple-touch-icon costuma ser o maior).</summary>
    private static IEnumerable<Uri> FindIcons(string html, Uri page) =>
        LinkTag().Matches(html)
            .Select(m => m.Value)
            .Select(tag => (Rel: Attr(tag, "rel")?.ToLowerInvariant() ?? "", Href: Attr(tag, "href"), Sizes: Attr(tag, "sizes")))
            .Where(l => l.Href is not null && (l.Rel.Split(' ').Contains("icon") || l.Rel.Contains("apple-touch-icon")))
            .Where(l => !l.Href!.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) && !l.Href.StartsWith("data:"))
            .OrderByDescending(l => l.Rel.Contains("apple-touch-icon") ? 1000 : ParseSize(l.Sizes))
            .Select(l => Uri.TryCreate(page, System.Net.WebUtility.HtmlDecode(l.Href!), out var u) ? u : null)
            .OfType<Uri>();

    private static string? Attr(string tag, string name)
    {
        var m = Regex.Match(tag, $"""\b{name}\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))""", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value : null;
    }

    private static int ParseSize(string? sizes) =>
        sizes is not null && int.TryParse(sizes.Split('x', 'X')[0], out var n) ? n : 16;

    /// <summary>Decodifica (PNG, ICO, JPEG, GIF, WebP) e reduz para um PNG quadrado de <see cref="Size"/> px.</summary>
    private static string? Shrink(byte[] bytes)
    {
        try
        {
            using var source = new Bitmap(new MemoryStream(bytes));
            if (source.PixelSize.Width < 8 || source.PixelSize.Height < 8) return null;
            using var scaled = source.CreateScaledBitmap(new PixelSize(Size, Size), BitmapInterpolationMode.HighQuality);
            using var png = new MemoryStream();
#pragma warning disable CS0618 // a sobrecarga nova (BitmapEncoderOptions) não muda nada aqui: o padrão já é PNG
            scaled.Save(png);
#pragma warning restore CS0618
            return Convert.ToBase64String(png.ToArray());
        }
        catch
        {
            return null; // não é imagem (página de erro, SVG etc.)
        }
    }

    [GeneratedRegex("<link\\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkTag();
}
