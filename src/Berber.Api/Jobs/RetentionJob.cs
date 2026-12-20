using Berber.Api.Data;
using Berber.Api.Panel;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Jobs;

/// <summary>
/// KVKK storage limit: personal data is kept only as long as needed (ShopSettings.RetentionMonths,
/// 12 by default). Older appointments are anonymized; old messages and invites, which contain
/// names, phone numbers and email addresses, are deleted.
/// </summary>
public sealed class RetentionJob(AppDbContext db, TimeProvider clock, ILogger<RetentionJob> logger) : IBackgroundJob
{
    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var months = await db.ShopSettings.Select(s => s.RetentionMonths).SingleAsync(ct);
        var cutoff = now.AddMonths(-months);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var expired = await db.Appointments
            .Where(a => a.EndUtc < cutoff && a.AnonymizedUtc == null)
            .Select(a => a.Id)
            .ToListAsync(ct);

        var messages = await db.OutboxMessages
            .Where(m => m.SentUtc < cutoff || m.DueUtc < cutoff
                        || (m.AppointmentId != null && expired.Contains(m.AppointmentId.Value)))
            .ExecuteDeleteAsync(ct);

        var anonymized = await db.Appointments
            .Where(a => expired.Contains(a.Id))
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.CustomerName, CustomerDataService.AnonymizedName)
                .SetProperty(a => a.CustomerPhone, "")
                .SetProperty(a => a.CustomerEmail, (string?)null)
                .SetProperty(a => a.ManageTokenProtected, (string?)null)
                .SetProperty(a => a.AnonymizedUtc, now), ct);

        var invites = await db.Invites
            .Where(i => i.ExpiresUtc < cutoff || i.UsedUtc < cutoff)
            .ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);

        if (anonymized + messages + invites > 0)
        {
            logger.LogInformation(
                "Retention: anonymized {Appointments} appointments, deleted {Messages} messages and {Invites} invites older than {Months} months",
                anonymized, messages, invites, months);
        }
    }
}
