using System.Collections.Concurrent;
using Berber.Api.Domain;
using Berber.Api.Notifications;

namespace Berber.IntegrationTests.Notifications;

/// <summary>
/// Stands in for the real email/SMS providers in tests: remembers what was "sent".
/// Any recipient containing "fail" throws, to exercise retries deterministically.
/// </summary>
public sealed class RecordingChannel(string name) : INotificationChannel
{
    public static readonly ConcurrentDictionary<Guid, OutboxMessage> Sent = new();

    public string Name => name;

    public Task SendAsync(OutboxMessage message, CancellationToken ct)
    {
        if (message.To.Contains("fail", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Simulated provider outage");
        }

        Sent[message.Id] = message;
        return Task.CompletedTask;
    }
}
