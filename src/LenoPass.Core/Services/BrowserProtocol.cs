using System.Text.Json.Serialization;

namespace LenoPass.Services;

/// <summary>
/// Mensagens entre a extensão do navegador e o app (via NativeHost). Uma linha JSON por pedido e por resposta.
/// Tipos: status, pair, show, logins, get, check (o login enviado já está no cofre?) e save (salva ou atualiza).
/// </summary>
public sealed class BrowserRequest
{
    public string Type { get; set; } = "";
    /// <summary>Chave recebida no pareamento (obrigatória, exceto em pair e show).</summary>
    public string? Key { get; set; }
    /// <summary>Endereço da aba (logins e get).</summary>
    public string? Url { get; set; }
    /// <summary>Busca livre no cofre (logins).</summary>
    public string? Query { get; set; }
    /// <summary>Entrada pedida (get).</summary>
    public string? Id { get; set; }
    /// <summary>Código mostrado na extensão e no app para confirmar o pareamento (pair).</summary>
    public string? Code { get; set; }
    /// <summary>Navegador que está pareando, só para exibir (pair).</summary>
    public string? Browser { get; set; }
    /// <summary>Login enviado num formulário (check e save).</summary>
    public string? Username { get; set; }
    public string? Password { get; set; }
}

public sealed class BrowserResponse
{
    /// <summary>not_paired, locked, denied, busy, not_found, not_running, bad_request.</summary>
    public string? Error { get; set; }
    /// <summary>unlocked ou locked (status); ok (show); new, update ou same (check); saved (save).</summary>
    public string? Status { get; set; }
    public string? Key { get; set; }
    public string? Email { get; set; }
    /// <summary>Entrada a atualizar (check com status update).</summary>
    public string? Id { get; set; }
    public List<BrowserLogin>? Logins { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    /// <summary>O login é do site da aba: só então a extensão preenche (o resto só copia).</summary>
    public bool? Match { get; set; }
}

public sealed class BrowserLogin
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Username { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Icon { get; set; }
    public bool Match { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BrowserRequest))]
[JsonSerializable(typeof(BrowserResponse))]
internal sealed partial class BrowserJsonContext : JsonSerializerContext;
