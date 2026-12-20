using Microsoft.AspNetCore.Identity;

namespace Berber.Api.Auth;

/// <summary>A panel user: the shop owner or a barber. Customers never have accounts.</summary>
public class AppUser : IdentityUser;

public static class Roles
{
    public const string Owner = "Owner";
    public const string Barber = "Barber";

    public static readonly string[] All = [Owner, Barber];
}

public static class Policies
{
    /// <summary>Only the shop owner.</summary>
    public const string Owner = "owner";

    /// <summary>Anyone who works at the shop: owner or barber.</summary>
    public const string Staff = "staff";
}
