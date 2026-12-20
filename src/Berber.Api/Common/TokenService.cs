using System.Security.Cryptography;
using System.Text;

namespace Berber.Api.Common;

/// <summary>
/// Secret, unguessable tokens for links sent to customers (manage link) and barbers (invite).
/// Only the SHA-256 hash is stored, so a leaked database does not leak working links.
/// </summary>
public static class TokenService
{
    private const int TokenBytes = 32;

    public static (string Token, string Hash) Create()
    {
        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenBytes));
        return (token, Hash(token));
    }

    /// <returns>Lowercase hex SHA-256 of the token (64 chars).</returns>
    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
