using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;
using LenoPass.Api;
using LenoPass.Crypto;

namespace LenoPass.Services;

/// <summary>Erro devolvido pela API; <see cref="Code"/> é um dos valores de <see cref="ApiErrors"/>.</summary>
public sealed class ApiException(string code, HttpStatusCode status) : Exception(code)
{
    public string Code { get; } = code;
    public HttpStatusCode Status { get; } = status;
}

/// <summary>Chamadas HTTP ao LenoPass.Server.</summary>
public sealed class ApiClient : IDisposable
{
    private static readonly ApiJsonContext Json = ApiJsonContext.Default;
    private readonly HttpClient _http;

    public ApiClient(string serverUrl)
    {
        var uri = new Uri(serverUrl.TrimEnd('/') + "/");
        // O cofre é cifrado, mas o login (chave de autenticação) não pode trafegar em texto puro.
        if (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback)
            throw new ArgumentException("O servidor precisa usar HTTPS.");
        _http = new HttpClient { BaseAddress = uri, Timeout = TimeSpan.FromSeconds(30) };
    }

    public void SetToken(string? token) =>
        _http.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);

    public Task<KdfParams> PreloginAsync(string email) =>
        SendAsync(HttpMethod.Post, "api/prelogin", new PreloginRequest(email), Json.PreloginRequest, Json.KdfParams);

    public Task RegisterAsync(RegisterRequest req) =>
        SendAsync<RegisterRequest, ErrorResponse>(HttpMethod.Post, "api/register", req, Json.RegisterRequest, null);

    public Task<LoginResponse> LoginAsync(LoginRequest req) =>
        SendAsync(HttpMethod.Post, "api/login", req, Json.LoginRequest, Json.LoginResponse);

    public Task<TotpSetupResponse> SetupTotpAsync() =>
        SendAsync<object, TotpSetupResponse>(HttpMethod.Post, "api/2fa/setup", null, null, Json.TotpSetupResponse);

    public Task<TotpEnableResponse> EnableTotpAsync(string code) =>
        SendAsync(HttpMethod.Post, "api/2fa/enable", new TotpCodeRequest(code), Json.TotpCodeRequest, Json.TotpEnableResponse);

    public Task<AccountResponse> GetAccountAsync() =>
        SendAsync<object, AccountResponse>(HttpMethod.Get, "api/account", null, null, Json.AccountResponse);

    public Task<VaultUpdateResponse> ChangePasswordAsync(ChangePasswordRequest req) =>
        SendAsync(HttpMethod.Post, "api/account/password", req, Json.ChangePasswordRequest, Json.VaultUpdateResponse);

    public Task LogoutAsync() =>
        SendAsync<object, ErrorResponse>(HttpMethod.Post, "api/logout", null, null, null);

    public Task<List<DeviceInfo>> GetDevicesAsync() =>
        SendAsync<object, List<DeviceInfo>>(HttpMethod.Get, "api/devices", null, null, Json.ListDeviceInfo);

    public Task DeleteDeviceAsync(long id) =>
        SendAsync<object, ErrorResponse>(HttpMethod.Delete, $"api/devices/{id}", null, null, null);

    public Task<VaultResponse> GetVaultAsync() =>
        SendAsync<object, VaultResponse>(HttpMethod.Get, "api/vault", null, null, Json.VaultResponse);

    public Task<VaultUpdateResponse> PutVaultAsync(VaultUpdateRequest req) =>
        SendAsync(HttpMethod.Put, "api/vault", req, Json.VaultUpdateRequest, Json.VaultUpdateResponse);

    private async Task<TRes> SendAsync<TReq, TRes>(
        HttpMethod method, string path, TReq? body, JsonTypeInfo<TReq>? reqInfo, JsonTypeInfo<TRes>? resInfo)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null && reqInfo is not null)
            request.Content = JsonContent.Create(body, reqInfo);

        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            string code;
            try { code = (await response.Content.ReadFromJsonAsync(Json.ErrorResponse))?.Error ?? response.StatusCode.ToString(); }
            catch { code = response.StatusCode.ToString(); }
            throw new ApiException(code, response.StatusCode);
        }
        return resInfo is null ? default! : (await response.Content.ReadFromJsonAsync(resInfo))!;
    }

    public void Dispose() => _http.Dispose();
}
