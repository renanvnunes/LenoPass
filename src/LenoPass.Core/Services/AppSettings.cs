using System.Text.Json;
using System.Text.Json.Serialization;

namespace LenoPass.Services;

/// <summary>
/// Preferências, guardadas em ~/.config/LenoPass/settings.json (no Windows, %APPDATA%\LenoPass;
/// no Android, a pasta privada do app). Nada aqui é segredo do cofre.
/// </summary>
public sealed class AppSettings
{
    public string ServerUrl { get; set; } = "";
    public string Email { get; set; } = "";

    /// <summary>Recebido no primeiro login com 2FA; dispensa o código neste aparelho.</summary>
    public string? DeviceToken { get; set; }

    /// <summary>Busca novas versões sozinho (uma vez por dia) e avisa quando houver.</summary>
    public bool AutoUpdate { get; set; } = true;

    public DateTime LastUpdateCheck { get; set; }

    /// <summary>Extensões de navegador pareadas (hash SHA-256 da chave de cada uma).</summary>
    public List<string> BrowserKeys { get; set; } = [];

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LenoPass", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJsonContext.Default.AppSettings) ?? new()
                : new();
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return new();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, SettingsJsonContext.Default.AppSettings));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(tmp, FilePath, overwrite: true);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
