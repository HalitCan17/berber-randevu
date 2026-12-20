using Berber.Api.Common;

namespace Berber.UnitTests.Common;

public sealed class TokenServiceTests
{
    [Fact]
    public void Create_returns_url_safe_token_with_at_least_32_random_bytes()
    {
        var (token, _) = TokenService.Create();

        Assert.Matches("^[A-Za-z0-9_-]+$", token);
        Assert.True(token.Length >= 43); // 32 bytes in base64url without padding
    }

    [Fact]
    public void Hash_is_sha256_hex_and_never_equals_the_token()
    {
        var (token, hash) = TokenService.Create();

        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.NotEqual(token, hash);
        Assert.Equal(hash, TokenService.Hash(token));
    }

    [Fact]
    public void Tokens_are_unique()
    {
        var tokens = Enumerable.Range(0, 1000).Select(_ => TokenService.Create().Token).ToHashSet();

        Assert.Equal(1000, tokens.Count);
    }
}
