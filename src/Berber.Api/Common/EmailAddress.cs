using System.Net.Mail;

namespace Berber.Api.Common;

public static class EmailAddress
{
    /// <summary>A plain address like "ali@example.com": no display name, a dotted domain, at most 254 chars.</summary>
    public static bool TryNormalize(string? input, out string email)
    {
        email = input?.Trim() ?? "";
        return email.Length <= 254
            && MailAddress.TryCreate(email, out var parsed)
            && parsed.Address == email
            && parsed.Host.Contains('.');
    }
}
