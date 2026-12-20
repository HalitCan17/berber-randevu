using System.Net;
using System.Net.Http.Json;

namespace Berber.IntegrationTests.Auth;

/// <summary>
/// An HttpClient that behaves like the React panel: keeps cookies, fetches an anti-forgery token
/// and sends it on every unsafe request. The token is tied to the signed-in user, so it is
/// refreshed after login and logout.
/// </summary>
public sealed class PanelClient
{
    public const string OwnerEmail = "owner@test.local";
    public const string OwnerPassword = "Owner-Test-123";

    public HttpClient Http { get; }

    private PanelClient(HttpClient http) => Http = http;

    public static async Task<PanelClient> AnonymousAsync(ApiFactory factory)
    {
        var client = new PanelClient(factory.CreateClient());
        await client.RefreshCsrfAsync();
        return client;
    }

    public static Task<PanelClient> OwnerAsync(ApiFactory factory) => SignedInAsync(factory, OwnerEmail, OwnerPassword);

    public static async Task<PanelClient> SignedInAsync(ApiFactory factory, string email, string password)
    {
        var client = await AnonymousAsync(factory);
        var response = await client.LoginAsync(email, password);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"Login failed for {email}: {response.StatusCode}");
        }

        return client;
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string password)
    {
        var response = await Http.PostAsJsonAsync("/api/auth/login", new { email, password });
        await RefreshCsrfAsync();
        return response;
    }

    public async Task RefreshCsrfAsync()
    {
        var csrf = await Http.GetFromJsonAsync<CsrfResponse>("/api/auth/csrf");
        Http.DefaultRequestHeaders.Remove(CsrfHeader);
        Http.DefaultRequestHeaders.Add(CsrfHeader, csrf!.Token);
    }

    public const string CsrfHeader = "X-XSRF-TOKEN";

    private sealed record CsrfResponse(string Token);
}
