using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Onboarding.Infrastructure.Security;

namespace Onboarding.UnitTests.Security;

public class NationalIdEncryptorTests
{
    private static NationalIdEncryptor Create(string? key = null)
        => new(Options.Create(new SecurityOptions
        {
            NationalIdKey = key ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        }));

    [Fact]
    public void Round_trips_and_does_not_leak_the_plain_text()
    {
        var enc = Create();
        var cipher = enc.Encrypt("1234567890123");
        Assert.DoesNotContain("1234567890123", cipher);
        Assert.Equal("1234567890123", enc.Decrypt(cipher));
    }

    [Fact]
    public void Same_input_gives_different_ciphertext_each_time()
    {
        var enc = Create();
        Assert.NotEqual(enc.Encrypt("1234567890123"), enc.Encrypt("1234567890123"));
    }

    [Fact]
    public void Tampered_ciphertext_is_rejected()
    {
        var enc = Create();
        var bytes = Convert.FromBase64String(enc.Encrypt("1234567890123"));
        bytes[^1] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => enc.Decrypt(Convert.ToBase64String(bytes)));
    }

    [Fact]
    public void A_different_key_cannot_decrypt()
    {
        var cipher = Create().Encrypt("1234567890123");
        Assert.ThrowsAny<CryptographicException>(() => Create().Decrypt(cipher));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-base64!!")]
    [InlineData("AAAA")]   // base64 ถูกแต่สั้นกว่า 32 ไบต์
    public void Missing_or_malformed_key_fails_fast(string key)
        => Assert.Throws<InvalidOperationException>(() => Create(key));
}
