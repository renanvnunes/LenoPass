namespace LenoPass.Services;

/// <summary>Decide se um login do cofre pertence ao site aberto no navegador.</summary>
public static class SiteMatch
{
    // Domínios de segundo nível comuns (com.br, co.uk...): o domínio "do site" leva mais um rótulo
    private static readonly HashSet<string> SecondLevel = ["com", "net", "org", "gov", "edu", "co", "ac", "gob", "mil", "nom", "art", "blog", "app"];

    /// <summary>"accounts.google.com" → "google.com"; "www.bb.com.br" → "bb.com.br"; IPs e localhost ficam como estão.</summary>
    public static string BaseDomain(string host)
    {
        host = host.ToLowerInvariant().TrimEnd('.');
        if (System.Net.IPAddress.TryParse(host, out _)) return host;
        var labels = host.Split('.');
        if (labels.Length <= 2) return host;
        var take = labels[^1].Length == 2 && SecondLevel.Contains(labels[^2]) ? 3 : 2;
        return string.Join('.', labels[^Math.Min(take, labels.Length)..]);
    }

    /// <summary>Mesmo site: o domínio base é igual (login de accounts.google.com vale em mail.google.com).</summary>
    public static bool Matches(string? entryUrl, string? pageUrl)
    {
        var entryHost = FaviconService.HostOf(entryUrl);
        var pageHost = FaviconService.HostOf(pageUrl);
        return entryHost is not null && pageHost is not null && BaseDomain(entryHost) == BaseDomain(pageHost);
    }
}
