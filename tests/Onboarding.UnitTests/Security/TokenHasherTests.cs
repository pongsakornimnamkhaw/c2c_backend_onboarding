using Onboarding.Infrastructure.Security;

namespace Onboarding.UnitTests.Security;

public class TokenHasherTests
{
    private readonly TokenHasher _hasher = new();

    [Fact]
    public void Generated_tokens_are_unique_and_url_safe()
    {
        var a = _hasher.GenerateToken();
        var b = _hasher.GenerateToken();
        Assert.NotEqual(a, b);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", a);   // 32 ไบต์ → base64url 43 ตัว ไม่มี padding
    }

    [Fact]
    public void Hash_is_stable_lowercase_sha256_hex_and_never_equals_the_token()
    {
        // SHA-256("abc") ตามมาตรฐาน
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", _hasher.Hash("abc"));
        var token = _hasher.GenerateToken();
        Assert.Equal(_hasher.Hash(token), _hasher.Hash(token));
        Assert.NotEqual(token, _hasher.Hash(token));
    }
}
