using Berber.Api.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Berber.Api.Common;

public sealed record ManageToken(string Token, string Hash, string Protected);

/// <summary>
/// Creates manage-link tokens and rebuilds their URLs later.
/// Lookup uses the SHA-256 hash; the encrypted copy exists only to put the link into messages
/// the customer did not trigger themselves (reminders, cancellation by the shop).
/// </summary>
public sealed class ManageLinks(IDataProtectionProvider dataProtection, IOptions<AppOptions> app)
{
    private readonly IDataProtector _protector = dataProtection.CreateProtector("Berber.ManageToken.v1");

    public ManageToken Create()
    {
        var (token, hash) = TokenService.Create();
        return new ManageToken(token, hash, _protector.Protect(token));
    }

    public string Url(string token) => app.Value.ManageUrl(token);

    /// <summary>
    /// The appointment's manage URL rebuilt from its encrypted token, or the shop's home page when
    /// no encrypted token is stored (or it can no longer be decrypted, e.g. after the keys were lost).
    /// </summary>
    public string UrlFor(Appointment appointment)
    {
        if (appointment.ManageTokenProtected is { } stored)
        {
            try
            {
                return Url(_protector.Unprotect(stored));
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                // Fall through to the home page: a message without a link beats no message.
            }
        }

        return app.Value.PublicBaseUrl;
    }
}
