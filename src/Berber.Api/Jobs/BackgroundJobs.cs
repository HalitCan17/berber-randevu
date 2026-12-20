namespace Berber.Api.Jobs;

/// <summary>One unit of recurring background work. Runs in its own DI scope each time.</summary>
public interface IBackgroundJob
{
    Task RunAsync(CancellationToken ct);
}

public sealed class JobsOptions
{
    public const string Section = "Jobs";

    /// <summary>Turned off in integration tests, which run each job explicitly.</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>Runs <typeparamref name="TJob"/> every <c>interval</c> for the lifetime of the app.</summary>
public sealed class PeriodicJobService<TJob>(
    IServiceScopeFactory scopes, TimeSpan interval, bool enabled, ILogger<PeriodicJobService<TJob>> logger)
    : BackgroundService where TJob : IBackgroundJob
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<TJob>().RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // A failing run (database briefly down...) must not stop future runs.
                logger.LogError(ex, "Background job {Job} failed", typeof(TJob).Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

public static class BackgroundJobRegistration
{
    public static IServiceCollection AddBackgroundJob<TJob>(this IServiceCollection services, TimeSpan interval, bool enabled)
        where TJob : class, IBackgroundJob
    {
        services.AddScoped<TJob>();
        services.AddHostedService(sp => new PeriodicJobService<TJob>(
            sp.GetRequiredService<IServiceScopeFactory>(), interval, enabled,
            sp.GetRequiredService<ILogger<PeriodicJobService<TJob>>>()));
        return services;
    }
}
