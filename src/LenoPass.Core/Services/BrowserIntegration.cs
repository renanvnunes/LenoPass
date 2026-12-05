using System.Text.Json;
using Microsoft.Win32;

namespace LenoPass.Services;

/// <summary>
/// Registra o LenoPass como "native messaging host" nos navegadores baseados no Chromium (Chrome, Chromium,
/// Brave, Edge, Vivaldi), só para a extensão do LenoPass. Roda a cada abertura do app: se o executável mudou de
/// lugar (atualização, build local), o registro acompanha.
/// </summary>
public static class BrowserIntegration
{
    /// <summary>ID fixo da extensão (vem da "key" do manifest.json dela).</summary>
    public const string ExtensionId = "lgkpjgjlgbjikcgoiakknbpljhnllpnf";

    private static readonly string[] LinuxBrowserDirs =
    [
        "google-chrome", "google-chrome-beta", "google-chrome-unstable", "chromium",
        "BraveSoftware/Brave-Browser", "microsoft-edge", "vivaldi",
    ];

    private static readonly string[] WindowsRegistryKeys =
    [
        @"Software\Google\Chrome\NativeMessagingHosts",
        @"Software\Chromium\NativeMessagingHosts",
        @"Software\Microsoft\Edge\NativeMessagingHosts",
        @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts",
    ];

    public static void Register()
    {
        try
        {
            var exe = Environment.ProcessPath;
            // Rodando via "dotnet LenoPass.dll": não há executável próprio para o navegador abrir
            if (exe is null || Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                return;

            var manifest = Manifest(exe);
            if (OperatingSystem.IsLinux())
                RegisterLinux(manifest);
            else if (OperatingSystem.IsWindows())
                RegisterWindows(manifest);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[LenoPass] registro no navegador falhou: {e.Message}");
        }
    }

    private static string Manifest(string exe)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("name", NativeHost.Name);
            json.WriteString("description", "LenoPass");
            json.WriteString("path", exe);
            json.WriteString("type", "stdio");
            json.WriteStartArray("allowed_origins");
            json.WriteStringValue($"chrome-extension://{ExtensionId}/");
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void RegisterLinux(string manifest)
    {
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } x
            ? x
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        foreach (var browser in LinuxBrowserDirs)
        {
            var dir = Path.Combine(config, browser);
            if (!Directory.Exists(dir)) continue; // navegador não instalado
            var hosts = Path.Combine(dir, "NativeMessagingHosts");
            Directory.CreateDirectory(hosts);
            WriteIfChanged(Path.Combine(hosts, NativeHost.Name + ".json"), manifest);
        }
    }

    private static void RegisterWindows(string manifest)
    {
        if (!OperatingSystem.IsWindows()) return;
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LenoPass");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, NativeHost.Name + ".json");
        WriteIfChanged(file, manifest);
        foreach (var key in WindowsRegistryKeys)
        {
            using var reg = Registry.CurrentUser.CreateSubKey($@"{key}\{NativeHost.Name}");
            reg.SetValue("", file);
        }
    }

    private static void WriteIfChanged(string path, string content)
    {
        if (File.Exists(path) && File.ReadAllText(path) == content) return;
        File.WriteAllText(path, content);
    }
}
