using System.Text.Json.Serialization;

namespace LenoPass.Models;

/// <summary>Conteúdo do cofre. É serializado em JSON e cifrado inteiro antes de ir para o servidor.</summary>
public sealed class VaultData
{
    public List<VaultEntry> Entries { get; set; } = [];
}

public sealed class VaultEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Url { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "Sem título" : Title;

    /// <summary>Letra mostrada no lugar do ícone do site.</summary>
    [JsonIgnore]
    public string Initial => DisplayTitle[..1].ToUpperInvariant();
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(VaultData))]
public sealed partial class VaultJsonContext : JsonSerializerContext;
