using System.Security.Cryptography;
using LenoPass.Crypto;

namespace LenoPass.Tests;

public class KeyDerivationTests
{
    // Parâmetros leves só para o teste ser rápido
    private static readonly KdfParams Kdf = new(Convert.ToBase64String(new byte[16]), KdfParams.MinMemoryKiB, 2, 1);

    [Fact]
    public void Same_password_gives_same_keys()
    {
        using var a = KeyDerivation.Derive("senha correta", Kdf);
        using var b = KeyDerivation.Derive("senha correta", Kdf);
        Assert.Equal(a.AuthKey, b.AuthKey);
        Assert.Equal(a.EncryptionKey, b.EncryptionKey);
    }

    [Fact]
    public void Auth_key_is_independent_from_encryption_key()
    {
        using var keys = KeyDerivation.Derive("senha", Kdf);
        Assert.Equal(32, keys.AuthKey.Length);
        Assert.NotEqual(keys.AuthKey, keys.EncryptionKey);
    }

    [Fact]
    public void Different_password_or_salt_gives_different_keys()
    {
        using var a = KeyDerivation.Derive("senha", Kdf);
        using var b = KeyDerivation.Derive("senha2", Kdf);
        using var c = KeyDerivation.Derive("senha", Kdf with { Salt = Convert.ToBase64String(new byte[16] { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }) });
        Assert.NotEqual(a.EncryptionKey, b.EncryptionKey);
        Assert.NotEqual(a.EncryptionKey, c.EncryptionKey);
    }

    [Fact]
    public void Weak_params_are_rejected()
    {
        Assert.True(KdfParams.CreateDefault().IsStrongEnough);
        Assert.False((Kdf with { MemoryKiB = 1024 }).IsStrongEnough);
        Assert.False((Kdf with { Iterations = 1 }).IsStrongEnough);
    }
}

public class VaultCipherTests
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);

    [Fact]
    public void Round_trip()
    {
        var data = "{\"entries\":[]}"u8.ToArray();
        Assert.Equal(data, VaultCipher.Open(Key, VaultCipher.Seal(Key, data)));
    }

    [Fact]
    public void Each_seal_uses_a_new_nonce()
    {
        var data = "x"u8.ToArray();
        Assert.NotEqual(VaultCipher.Seal(Key, data), VaultCipher.Seal(Key, data));
    }

    [Fact]
    public void Wrong_key_fails()
    {
        var blob = VaultCipher.Seal(Key, "segredo"u8);
        Assert.ThrowsAny<CryptographicException>(() => VaultCipher.Open(RandomNumberGenerator.GetBytes(32), blob));
    }

    [Theory]
    [InlineData(0)]  // versão
    [InlineData(5)]  // nonce
    [InlineData(20)] // tag
    [InlineData(-1)] // dados
    public void Any_tampered_byte_fails(int index)
    {
        var blob = VaultCipher.Seal(Key, "segredo"u8);
        blob[index < 0 ? blob.Length + index : index] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => VaultCipher.Open(Key, blob));
    }
}

public class TotpTests
{
    // Vetor da RFC 6238 (SHA-1): segredo "12345678901234567890", T = 59 s → 94287082 (8 dígitos)
    private static readonly byte[] RfcSecret = "12345678901234567890"u8.ToArray();

    [Fact]
    public void Matches_rfc_6238_vectors()
    {
        Assert.Equal("94287082", Totp.Compute(RfcSecret, 59 / 30, 8));
        Assert.Equal("07081804", Totp.Compute(RfcSecret, 1111111109 / 30, 8));
        Assert.Equal("287082", Totp.Compute(RfcSecret, 59 / 30));
    }

    [Fact]
    public void Accepts_neighbor_steps_but_not_reused_ones()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var step = Totp.StepAt(now);

        Assert.True(Totp.Verify(RfcSecret, Totp.Compute(RfcSecret, step - 1), 0, now, out _));
        Assert.True(Totp.Verify(RfcSecret, Totp.Compute(RfcSecret, step), 0, now, out var matched));
        Assert.Equal(step, matched);
        Assert.False(Totp.Verify(RfcSecret, Totp.Compute(RfcSecret, step), step, now, out _));
        Assert.False(Totp.Verify(RfcSecret, Totp.Compute(RfcSecret, step + 5), 0, now, out _));
    }

    [Fact]
    public void Base32_matches_known_value()
    {
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", Totp.ToBase32(RfcSecret));
    }
}
