using System.ComponentModel;
using System.Text.Json.Serialization;
using Avalonia.Media.Imaging;

namespace LenoPass.Models;

/// <summary>Conteúdo do cofre. É serializado em JSON e cifrado inteiro antes de ir para o servidor.</summary>
public sealed class VaultData
{
    public List<VaultEntry> Entries { get; set; } = [];
}

public sealed class VaultEntry : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Url { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Ícone do site: PNG pequeno em base64 (ver FaviconService). Null se ainda não buscou ou não tem.</summary>
    public string? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value) return;
            _icon = value;
            _iconImage = null;
            _iconDecoded = false;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IconImage)));
        }
    }

    /// <summary>Última busca do ícone (com ou sem sucesso), para não tentar de novo toda vez.</summary>
    public DateTimeOffset? IconChecked { get; set; }

    /// <summary>Site da última busca: se o endereço mudar de site, busca de novo.</summary>
    public string? IconHost { get; set; }

    private string? _icon;
    private Bitmap? _iconImage;
    private bool _iconDecoded;

    [JsonIgnore]
    public Bitmap? IconImage
    {
        get
        {
            if (!_iconDecoded)
            {
                _iconDecoded = true;
                try { _iconImage = _icon is null ? null : new Bitmap(new MemoryStream(Convert.FromBase64String(_icon))); }
                catch { _iconImage = null; }
            }
            return _iconImage;
        }
    }

    [JsonIgnore]
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "Sem título" : Title;

    /// <summary>Letra mostrada no lugar do ícone do site.</summary>
    [JsonIgnore]
    public string Initial => DisplayTitle[..1].ToUpperInvariant();
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(VaultData))]
public sealed partial class VaultJsonContext : JsonSerializerContext;
