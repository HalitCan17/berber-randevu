namespace Berber.Api.Common;

/// <summary>Bound from the "App" configuration section.</summary>
public sealed class AppOptions
{
    public const string Section = "App";

    /// <summary>Public URL of the web app, used to build links in messages (no trailing slash).</summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:5173";

    public string ManageUrl(string token) => $"{PublicBaseUrl.TrimEnd('/')}/randevu/{token}";

    public string InviteUrl(string token) => $"{PublicBaseUrl.TrimEnd('/')}/davet/{token}";
}
