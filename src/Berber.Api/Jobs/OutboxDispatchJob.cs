using Berber.Api.Data;
using Berber.Api.Domain;
using Berber.Api.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Jobs;

/// <summary>
/// Delivers due outbox messages. A failed message is retried with a doubling delay (30 s, 1 min,
/// 2 min, 4 min) and given up after <see cref="MaxAttempts"/>; the panel's message log shows it.
/// Delivery is at-least-once: if the provider accepted a message but saving "sent" failed, it is
/// sent again on the next run.
/// </summary>
public sealed class OutboxDispatchJob(
    AppDbContext db, IEnumerable<INotificationChannel> channels, TimeProvider clock, ILogger<OutboxDispatchJob> logger)
    : IBackgroundJob
{
    public const int MaxAttempts = 5;
    public const int BatchSize = 50;

    private readonly Dictionary<string, INotificationChannel> _channels =
        channels.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.Last());

    public static TimeSpan RetryDelay(int attemptsSoFar) => TimeSpan.FromSeconds(30 * Math.Pow(2, attemptsSoFar - 1));

    public async Task RunAsync(CancellationToken ct)
    {
        // Keep taking batches until nothing is due; failures are rescheduled into the future,
        // so the loop always ends.
        while (await DispatchBatchAsync(ct) == BatchSize)
        {
        }
    }

    private async Task<int> DispatchBatchAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();

        // SKIP LOCKED: if a second instance runs at the same time, each takes different rows.
        var batch = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE sent_utc IS NULL AND attempts < {MaxAttempts} AND due_utc <= {now}
                ORDER BY due_utc
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        foreach (var message in batch)
        {
            message.Attempts++;
            try
            {
                if (!_channels.TryGetValue(message.Channel, out var channel))
                {
                    throw new InvalidOperationException($"No delivery channel named '{message.Channel}'.");
                }

                await channel.SendAsync(message, ct);
                message.SentUtc = clock.GetUtcNow();
                message.LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.LastError = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
                message.DueUtc = clock.GetUtcNow() + RetryDelay(message.Attempts);
                logger.Log(message.Attempts >= MaxAttempts ? LogLevel.Error : LogLevel.Warning,
                    "Sending {Kind} via {Channel} failed (attempt {Attempt}/{Max}): {Error}",
                    message.Kind, message.Channel, message.Attempts, MaxAttempts, message.LastError);
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return batch.Count;
    }
}
