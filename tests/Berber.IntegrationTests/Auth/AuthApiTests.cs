using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Berber.Api.Common;
using Microsoft.EntityFrameworkCore;

namespace Berber.IntegrationTests.Auth;

[Collection("api")]
public sealed class AuthApiTests(ApiFactory factory)
{
    private const string BarberPassword = "Barber-Test-123";

    // ---- login / session ----

    [Fact]
    public async Task Login_with_valid_credentials_sets_cookie_and_me_returns_owner()
    {
        var client = await PanelClient.AnonymousAsync(factory);

        var login = await client.LoginAsync(PanelClient.OwnerEmail, PanelClient.OwnerPassword);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), c => c.Contains("httponly", StringComparison.OrdinalIgnoreCase));
        var me = await client.Http.GetFromJsonAsync<Me>("/api/auth/me");
        Assert.Equal(PanelClient.OwnerEmail, me!.Email);
        Assert.Equal("Owner", me.Role);
    }

    [Fact]
    public async Task Login_with_wrong_password_returns_401()
    {
        var client = await PanelClient.AnonymousAsync(factory);

        var login = await client.LoginAsync(PanelClient.OwnerEmail, "wrong-password-1");

        await AssertProblemAsync(login, HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    [Fact]
    public async Task Me_without_login_returns_401()
    {
        var client = await PanelClient.AnonymousAsync(factory);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Logout_ends_the_session()
    {
        var client = await PanelClient.OwnerAsync(factory);

        var logout = await client.Http.PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Panel_requires_auth_401()
    {
        var client = await PanelClient.AnonymousAsync(factory);

        var response = await client.Http.PostAsJsonAsync("/api/panel/invites", new { email = "x@example.com" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode); // 401, not a redirect to a login page
    }

    [Fact]
    public async Task Unsafe_request_without_csrf_token_returns_400()
    {
        var client = await PanelClient.OwnerAsync(factory);
        client.Http.DefaultRequestHeaders.Remove(PanelClient.CsrfHeader);

        var response = await client.Http.PostAsJsonAsync("/api/panel/invites", new { email = "x@example.com" });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "csrf_invalid");
    }

    // ---- invites and roles ----

    [Fact]
    public async Task Owner_invites_barber_who_accepts_and_gets_a_linked_barber_profile()
    {
        var owner = await PanelClient.OwnerAsync(factory);
        var email = NewEmail();

        var token = await InviteAsync(owner, email);
        var anonymous = await PanelClient.AnonymousAsync(factory);
        var accept = await anonymous.Http.PostAsJsonAsync("/api/auth/accept-invite",
            new { token, password = BarberPassword, displayName = "Mehmet Usta" });

        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        await anonymous.RefreshCsrfAsync();
        var me = await anonymous.Http.GetFromJsonAsync<Me>("/api/auth/me"); // accepting signs the barber in
        Assert.Equal(email, me!.Email);
        Assert.Equal("Barber", me.Role);
        Assert.NotNull(me.BarberId);

        await using var db = factory.CreateDbContext();
        var barber = await db.Barbers.SingleAsync(b => b.Id == me.BarberId);
        Assert.Equal("Mehmet Usta", barber.DisplayName);
        Assert.True(barber.IsActive);
        Assert.NotNull(barber.UserId);
    }

    [Fact]
    public async Task Invite_writes_email_to_outbox()
    {
        var owner = await PanelClient.OwnerAsync(factory);
        var email = NewEmail();

        await InviteAsync(owner, email);

        await using var db = factory.CreateDbContext();
        Assert.True(await db.OutboxMessages.AnyAsync(m => m.To == email && m.Channel == "email"));
    }

    [Fact]
    public async Task Barber_cannot_access_owner_endpoints_403()
    {
        var barber = await CreateBarberAsync();

        var response = await barber.Http.PostAsJsonAsync("/api/panel/invites", new { email = NewEmail() });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Invite_is_single_use()
    {
        var owner = await PanelClient.OwnerAsync(factory);
        var token = await InviteAsync(owner, NewEmail());
        var anonymous = await PanelClient.AnonymousAsync(factory);

        var first = await anonymous.Http.PostAsJsonAsync("/api/auth/accept-invite",
            new { token, password = BarberPassword, displayName = "Bir" });
        var other = await PanelClient.AnonymousAsync(factory);
        var second = await other.Http.PostAsJsonAsync("/api/auth/accept-invite",
            new { token, password = BarberPassword, displayName = "İki" });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await AssertProblemAsync(second, HttpStatusCode.BadRequest, "invite_invalid");
    }

    [Fact]
    public async Task Expired_invite_is_rejected()
    {
        var owner = await PanelClient.OwnerAsync(factory);
        var token = await InviteAsync(owner, NewEmail());
        await using (var db = factory.CreateDbContext())
        {
            var hash = TokenService.Hash(token);
            await db.Invites.Where(i => i.TokenHash == hash)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresUtc, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }

        var anonymous = await PanelClient.AnonymousAsync(factory);
        var info = await anonymous.Http.GetAsync($"/api/auth/invites/{token}");
        var accept = await anonymous.Http.PostAsJsonAsync("/api/auth/accept-invite",
            new { token, password = BarberPassword, displayName = "Geç Kalan" });

        Assert.Equal(HttpStatusCode.NotFound, info.StatusCode);
        await AssertProblemAsync(accept, HttpStatusCode.BadRequest, "invite_invalid");
    }

    [Fact]
    public async Task Weak_password_is_rejected_and_invite_stays_usable()
    {
        var owner = await PanelClient.OwnerAsync(factory);
        var token = await InviteAsync(owner, NewEmail());
        var anonymous = await PanelClient.AnonymousAsync(factory);

        var weak = await anonymous.Http.PostAsJsonAsync("/api/auth/accept-invite",
            new { token, password = "123", displayName = "Zayıf" });
        var strong = await anonymous.Http.PostAsJsonAsync("/api/auth/accept-invite",
            new { token, password = BarberPassword, displayName = "Güçlü" });

        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        using var problem = JsonDocument.Parse(await weak.Content.ReadAsStringAsync());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("password", out _));
        Assert.Equal(HttpStatusCode.OK, strong.StatusCode);
    }

    [Fact]
    public async Task Inviting_an_existing_user_email_returns_409()
    {
        var owner = await PanelClient.OwnerAsync(factory);

        var response = await owner.Http.PostAsJsonAsync("/api/panel/invites", new { email = PanelClient.OwnerEmail });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "email_in_use");
    }

    // ---- helpers ----

    private static string NewEmail() => $"berber-{Guid.NewGuid():N}@example.com";

    private static async Task<string> InviteAsync(PanelClient owner, string email)
    {
        var response = await owner.Http.PostAsJsonAsync("/api/panel/invites", new { email });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var invite = await response.Content.ReadFromJsonAsync<InviteCreated>();
        Assert.StartsWith("http", invite!.InviteUrl);
        return invite.InviteUrl[(invite.InviteUrl.LastIndexOf('/') + 1)..];
    }

    private async Task<PanelClient> CreateBarberAsync()
    {
        var owner = await PanelClient.OwnerAsync(factory);
        var email = NewEmail();
        var token = await InviteAsync(owner, email);
        var anonymous = await PanelClient.AnonymousAsync(factory);
        var accept = await anonymous.Http.PostAsJsonAsync("/api/auth/accept-invite",
            new { token, password = BarberPassword, displayName = "Test Berber" });
        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        return await PanelClient.SignedInAsync(factory, email, BarberPassword);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
    }

    private sealed record Me(string Email, string Role, Guid? BarberId);
    private sealed record InviteCreated(string InviteUrl, DateTimeOffset ExpiresUtc);
}
