using Berber.Api.Data;
using Berber.Api.Jobs;
using Berber.Api.Notifications;
using Berber.IntegrationTests.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace Berber.IntegrationTests;

/// <summary>
/// Boots the real API in memory against a throwaway PostgreSQL container.
/// One container is shared by every test class in the "api" collection.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public string ConnectionString => _db.GetConnectionString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        // All test requests come from the same in-memory client; don't let the per-IP limiter interfere.
        builder.UseSetting("RateLimiting:BookingPerMinute", "100000");
        // The app creates the first owner account on startup from these settings.
        builder.UseSetting("Seed:OwnerEmail", Auth.PanelClient.OwnerEmail);
        builder.UseSetting("Seed:OwnerPassword", Auth.PanelClient.OwnerPassword);
        // Background jobs would race with the tests; tests run each job explicitly with RunJobAsync.
        builder.UseSetting("Jobs:Enabled", "false");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<INotificationChannel>();
            services.AddSingleton<INotificationChannel>(new RecordingChannel("email"));
            services.AddSingleton<INotificationChannel>(new RecordingChannel("sms"));
        });
    }

    /// <summary>Runs one background job once, the way the scheduler would.</summary>
    public async Task RunJobAsync<TJob>() where TJob : IBackgroundJob
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TJob>().RunAsync(CancellationToken.None);
    }

    public async Task InitializeAsync()
    {
        await _db.StartAsync();

        // Touching Services boots the app, which migrates the database and seeds the owner on startup.
        _ = Services;
    }

    /// <summary>A fresh DbContext from the app's own DI container. Dispose it after use.</summary>
    public AppDbContext CreateDbContext() =>
        Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext();

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }
}

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>;
