using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Konscious.Security.Cryptography;

namespace LenoPass.Crypto;

/// <summary>Parâmetros do Argon2id de uma conta. O salt fica no servidor e é enviado antes do login.</summary>
public sealed record KdfParams(string Salt, int MemoryKiB, int Iterations, int Parallelism)
{
    // Mínimos aceitos pelo cliente: impede que um servidor adulterado enfraqueça a derivação.
    public const int MinMemoryKiB = 19 * 1024;
    public const int MinIterations = 2;

    public static KdfParams CreateDefault() =>
        new(Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)), 64 * 1024, 3, 4);

    [JsonIgnore]
    public bool IsStrongEnough =>
        MemoryKiB >= MinMemoryKiB && Iterations >= MinIterations && Parallelism is >= 1 and <= 16;
}

/// <summary>
/// Chaves derivadas da senha mestra. <see cref="AuthKey"/> vai para o servidor (login);
/// <see cref="EncryptionKey"/> nunca sai do aparelho (cifra o cofre).
/// </summary>
public sealed class MasterKeys(byte[] authKey, byte[] encryptionKey) : IDisposable
{
    public byte[] AuthKey { get; } = authKey;
    public byte[] EncryptionKey { get; } = encryptionKey;

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(AuthKey);
        CryptographicOperations.ZeroMemory(EncryptionKey);
    }
}

public static class KeyDerivation
{
    private static readonly byte[] AuthInfo = "lenopass-auth-v1"u8.ToArray();
    private static readonly byte[] EncryptionInfo = "lenopass-enc-v1"u8.ToArray();

    /// <summary>Argon2id(senha) → chave mestra → HKDF em duas chaves independentes.</summary>
    public static MasterKeys Derive(string password, KdfParams kdf)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        var master = Array.Empty<byte>();
        try
        {
            using var argon = new Argon2id(passwordBytes)
            {
                Salt = Convert.FromBase64String(kdf.Salt),
                MemorySize = kdf.MemoryKiB,
                Iterations = kdf.Iterations,
                DegreeOfParallelism = kdf.Parallelism,
            };
            master = argon.GetBytes(32);

            return new MasterKeys(
                HKDF.Expand(HashAlgorithmName.SHA256, master, 32, AuthInfo),
                HKDF.Expand(HashAlgorithmName.SHA256, master, 32, EncryptionInfo));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(master);
        }
    }
}
