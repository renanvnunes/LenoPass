using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace LenoPass.Crypto;

/// <summary>Códigos de 6 dígitos (RFC 6238, HMAC-SHA1, passo de 30 s), compatíveis com Aegis e Google Authenticator.</summary>
public static class Totp
{
    private const int StepSeconds = 30;
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static byte[] GenerateSecret() => RandomNumberGenerator.GetBytes(20);

    public static long StepAt(DateTimeOffset time) => time.ToUnixTimeSeconds() / StepSeconds;

    public static string Compute(byte[] secret, long step, int digits = 6)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[20];
        HMACSHA1.HashData(secret, counter, hash);

        var offset = hash[^1] & 0x0F;
        var value = BinaryPrimitives.ReadInt32BigEndian(hash.Slice(offset, 4)) & 0x7FFFFFFF;
        return (value % (int)Math.Pow(10, digits)).ToString().PadLeft(digits, '0');
    }

    /// <summary>
    /// Aceita o código do passo atual e dos vizinhos (±30 s de diferença de relógio). Só aceita passos
    /// depois de <paramref name="lastUsedStep"/>, para que um código não seja usado duas vezes.
    /// </summary>
    public static bool Verify(byte[] secret, string code, long lastUsedStep, DateTimeOffset now, out long matchedStep)
    {
        matchedStep = 0;
        code = code.Replace(" ", "");
        if (code.Length != 6) return false;

        var current = StepAt(now);
        var found = false;
        for (var step = current - 1; step <= current + 1; step++)
        {
            // Sem saída antecipada: o tempo de resposta não revela qual passo bateu.
            if (step > lastUsedStep && CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(Compute(secret, step)), Encoding.ASCII.GetBytes(code)))
            {
                found = true;
                matchedStep = step;
            }
        }
        return found;
    }

    /// <summary>Endereço otpauth:// para o app autenticador (QR code ou importação).</summary>
    public static string BuildUri(string issuer, string account, byte[] secret) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}" +
        $"?secret={ToBase32(secret)}&issuer={Uri.EscapeDataString(issuer)}";

    public static string ToBase32(byte[] data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Base32Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }
}
