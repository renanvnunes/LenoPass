using System.Text.Json.Serialization;
using LenoPass.Crypto;

namespace LenoPass.Api;

// Chaves e dados binários trafegam em base64.

public sealed record PreloginRequest(string Email);

public sealed record RegisterRequest(string Email, KdfParams Kdf, string AuthKey);

/// <summary>
/// <see cref="DeviceToken"/> identifica o aparelho: o servidor devolve um no primeiro login e, com ele,
/// os logins seguintes nesse aparelho não pedem o 2FA. <see cref="TotpCode"/> aceita o código de 6 dígitos
/// do autenticador ou um código de recuperação.
/// </summary>
public sealed record LoginRequest(string Email, string AuthKey, string? TotpCode, string? DeviceToken, string DeviceName);

public sealed record LoginResponse(string Token, string? DeviceToken, bool TotpEnabled);

public sealed record TotpSetupResponse(string Secret, string Uri);

public sealed record TotpCodeRequest(string Code);

/// <summary>Mostrados uma única vez: cada um substitui o código do autenticador em um login.</summary>
public sealed record TotpEnableResponse(string[] RecoveryCodes);

public sealed record AccountResponse(string Email, bool TotpEnabled, int RecoveryCodesLeft);

/// <summary>Troca a senha mestra enviando junto o cofre recifrado com a chave nova.</summary>
public sealed record ChangePasswordRequest(string CurrentAuthKey, KdfParams NewKdf, string NewAuthKey, long BaseRevision, string Data);

/// <summary>Datas em segundos Unix.</summary>
public sealed record DeviceInfo(long Id, string Name, long Created, long LastUsed, bool Current);

/// <summary><see cref="Data"/> é null enquanto o cofre nunca foi salvo.</summary>
public sealed record VaultResponse(long Revision, string? Data);

/// <summary>Só é aceito se <see cref="BaseRevision"/> for a revisão atual do servidor (senão, 409).</summary>
public sealed record VaultUpdateRequest(long BaseRevision, string Data);

public sealed record VaultUpdateResponse(long Revision);

public sealed record ErrorResponse(string Error);

public static class ApiErrors
{
    public const string InvalidCredentials = "invalid_credentials";
    public const string TotpRequired = "totp_required";
    public const string InvalidTotp = "invalid_totp";
    public const string RegistrationClosed = "registration_closed";
    public const string EmailTaken = "email_taken";
    public const string InvalidRequest = "invalid_request";
    public const string Conflict = "conflict";
    public const string NotFound = "not_found";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PreloginRequest))]
[JsonSerializable(typeof(KdfParams))]
[JsonSerializable(typeof(RegisterRequest))]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(LoginResponse))]
[JsonSerializable(typeof(TotpSetupResponse))]
[JsonSerializable(typeof(TotpCodeRequest))]
[JsonSerializable(typeof(TotpEnableResponse))]
[JsonSerializable(typeof(AccountResponse))]
[JsonSerializable(typeof(ChangePasswordRequest))]
[JsonSerializable(typeof(List<DeviceInfo>))]
[JsonSerializable(typeof(VaultResponse))]
[JsonSerializable(typeof(VaultUpdateRequest))]
[JsonSerializable(typeof(VaultUpdateResponse))]
[JsonSerializable(typeof(ErrorResponse))]
public sealed partial class ApiJsonContext : JsonSerializerContext;
