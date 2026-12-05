using System.Security.Cryptography;
using System.Text.Json;
using LenoPass.Api;
using LenoPass.Crypto;
using LenoPass.Models;

namespace LenoPass.Services;

/// <summary>Precisa do código do app autenticador para concluir o login.</summary>
public sealed class TotpRequiredException() : Exception("Código 2FA necessário.");

/// <summary>Cofre aberto: guarda a chave de criptografia enquanto o app está desbloqueado.</summary>
public sealed class VaultSession : IDisposable
{
    private readonly ApiClient _api;
    private MasterKeys _keys;
    private KdfParams _kdf;
    private long _revision;
    // Um salvamento por vez: o preenchimento de ícones em segundo plano e o usuário usam a mesma revisão
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    public VaultData Data { get; private set; } = new();
    public string Email { get; }
    public bool TotpEnabled { get; private set; }
    public ApiClient Api => _api;

    private VaultSession(ApiClient api, MasterKeys keys, KdfParams kdf, string email, bool totpEnabled)
    {
        _api = api;
        _keys = keys;
        _kdf = kdf;
        Email = email;
        TotpEnabled = totpEnabled;
    }

    private static string DeviceName => OperatingSystem.IsAndroid() ? "Android" : Environment.MachineName;

    public static async Task CreateAccountAsync(string serverUrl, string email, string password)
    {
        using var api = new ApiClient(serverUrl);
        var kdf = KdfParams.CreateDefault();
        using var keys = await Task.Run(() => KeyDerivation.Derive(password, kdf));
        await api.RegisterAsync(new RegisterRequest(email, kdf, Convert.ToBase64String(keys.AuthKey)));
    }

    /// <param name="totpCode">Código do autenticador ou código de recuperação.</param>
    /// <exception cref="TotpRequiredException">A conta tem 2FA e este aparelho ainda não é confiável.</exception>
    public static async Task<VaultSession> LoginAsync(AppSettings settings, string password, string? totpCode)
    {
        var api = new ApiClient(settings.ServerUrl);
        MasterKeys? keys = null;
        try
        {
            var kdf = await api.PreloginAsync(settings.Email);
            if (!kdf.IsStrongEnough)
                throw new InvalidOperationException("O servidor enviou parâmetros de segurança fracos demais.");

            // Argon2id leva ~1 s de propósito; fora da thread da interface
            keys = await Task.Run(() => KeyDerivation.Derive(password, kdf));

            LoginResponse login;
            try
            {
                login = await api.LoginAsync(new LoginRequest(
                    settings.Email, Convert.ToBase64String(keys.AuthKey), totpCode, settings.DeviceToken, DeviceName));
            }
            catch (ApiException e) when (e.Code == ApiErrors.TotpRequired)
            {
                throw new TotpRequiredException();
            }

            if (login.DeviceToken is not null)
            {
                settings.DeviceToken = login.DeviceToken;
                settings.Save();
            }
            api.SetToken(login.Token);

            var session = new VaultSession(api, keys, kdf, settings.Email, login.TotpEnabled);
            await session.ReloadAsync();
            return session;
        }
        catch
        {
            keys?.Dispose();
            api.Dispose();
            throw;
        }
    }

    public async Task ReloadAsync()
    {
        var vault = await _api.GetVaultAsync();
        _revision = vault.Revision;
        Data = vault.Data is null
            ? new VaultData()
            : JsonSerializer.Deserialize(
                VaultCipher.Open(_keys.EncryptionKey, Convert.FromBase64String(vault.Data)),
                VaultJsonContext.Default.VaultData) ?? new VaultData();
    }

    /// <exception cref="ApiException">Com <see cref="ApiErrors.Conflict"/>: outro aparelho salvou antes; recarregue.</exception>
    public async Task SaveAsync()
    {
        await _saveLock.WaitAsync();
        try
        {
            var result = await _api.PutVaultAsync(new VaultUpdateRequest(_revision, SealVault(_keys)));
            _revision = result.Revision;
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private string SealVault(MasterKeys keys) =>
        Convert.ToBase64String(VaultCipher.Seal(keys.EncryptionKey,
            JsonSerializer.SerializeToUtf8Bytes(Data, VaultJsonContext.Default.VaultData)));

    /// <summary>Confere a senha mestra sem falar com o servidor (para ações sensíveis, como exportar).</summary>
    public async Task<bool> VerifyPasswordAsync(string password)
    {
        using var keys = await Task.Run(() => KeyDerivation.Derive(password, _kdf));
        return CryptographicOperations.FixedTimeEquals(keys.AuthKey, _keys.AuthKey);
    }

    /// <summary>
    /// Troca a senha mestra: deriva chaves novas (com salt novo), recifra o cofre e envia tudo de uma vez.
    /// Os outros aparelhos são desconectados e entram com a senha nova.
    /// </summary>
    /// <returns>false se a senha atual está errada.</returns>
    public async Task<bool> ChangePasswordAsync(string currentPassword, string newPassword)
    {
        if (!await VerifyPasswordAsync(currentPassword))
            return false;

        var newKdf = KdfParams.CreateDefault();
        var newKeys = await Task.Run(() => KeyDerivation.Derive(newPassword, newKdf));
        try
        {
            var result = await _api.ChangePasswordAsync(new ChangePasswordRequest(
                Convert.ToBase64String(_keys.AuthKey), newKdf, Convert.ToBase64String(newKeys.AuthKey),
                _revision, SealVault(newKeys)));
            _revision = result.Revision;
        }
        catch
        {
            newKeys.Dispose();
            throw;
        }

        _keys.Dispose();
        _keys = newKeys;
        _kdf = newKdf;
        return true;
    }

    public void MarkTotpEnabled() => TotpEnabled = true;

    /// <summary>Encerra a sessão no servidor (melhor esforço: sem rede, ela expira sozinha).</summary>
    public async Task LogoutAsync()
    {
        try { await _api.LogoutAsync(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or ApiException) { }
    }

    public void Dispose()
    {
        _keys.Dispose();
        _api.Dispose();
        Data = new VaultData();
    }
}
