using System.Security.Cryptography;

namespace LenoPass.Crypto;

/// <summary>
/// Cifra o cofre com AES-256-GCM. Formato: versão (1) | nonce (12) | tag (16) | dados cifrados.
/// O byte de versão entra como dado autenticado: alterar qualquer byte faz <see cref="Open"/> falhar.
/// </summary>
public static class VaultCipher
{
    private const byte Version = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 1 + NonceSize + TagSize;

    public static byte[] Seal(byte[] key, ReadOnlySpan<byte> plaintext)
    {
        var blob = new byte[HeaderSize + plaintext.Length];
        blob[0] = Version;
        var nonce = blob.AsSpan(1, NonceSize);
        var tag = blob.AsSpan(1 + NonceSize, TagSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, blob.AsSpan(HeaderSize), tag, blob.AsSpan(0, 1));
        return blob;
    }

    /// <exception cref="CryptographicException">Chave errada, versão desconhecida ou dados adulterados.</exception>
    public static byte[] Open(byte[] key, ReadOnlySpan<byte> blob)
    {
        if (blob.Length < HeaderSize || blob[0] != Version)
            throw new CryptographicException("Formato do cofre não reconhecido.");

        var plaintext = new byte[blob.Length - HeaderSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(blob.Slice(1, NonceSize), blob[HeaderSize..], blob.Slice(1 + NonceSize, TagSize), plaintext, blob[..1]);
        return plaintext;
    }
}
