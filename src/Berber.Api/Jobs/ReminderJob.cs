using Berber.Api.Common;
using Berber.Api.Data;
using Berber.Api.Domain;
using Berber.Api.Notifications;
using Berber.Api.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Jobs;

/// <summary>
/// Queues "see you tomorrow" (24 h before) and "see you soon" (2 h before) reminders.
/// A <see cref="ReminderLog"/> row per appointment and kind makes each reminder go out at most once,
/// even if the job runs twice. Rescheduling clears the log, so the new time gets its own reminders.
/// </summary>
public sealed class ReminderJob(
    AppDbContext db, ScheduleRepository schedules, TimeProvider clock, ManageLinks links, ILogger<ReminderJob> logger)
    : IBackgroundJob
{
    public async Task RunAsync(CancellationToken ct)
    {
        var shop = await schedules.GetShopAsync(ct);
        await QueueAsync(shop, NotificationKind.Reminder24h, TimeSpan.FromHours(24), TimeSpan.FromHours(2), ct);
        await QueueAsync(shop, NotificationKind.Reminder2h, TimeSpan.FromHours(2), TimeSpan.Zero, ct);
    }

    /// <summary>
    /// Appointments starting within (now + <paramref name="until"/>, now + <paramref name="before"/>]
    /// that were booked before that window opened: someone who books for tomorrow evening an hour
    /// ago just got a confirmation and needs no "see you tomorrow".
    /// </summary>
    private async Task QueueAsync(
        ShopContext shop, NotificationKind kind, TimeSpan before, TimeSpan until, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var windowEnd = now + before;
        var windowStart = now + until;
        var hours = before.TotalHours;

        var due = await db.Appointments
            .Include(a => a.Barber).Include(a => a.Service)
            .Where(a => a.Status == AppointmentStatus.Booked && a.AnonymizedUtc == null
                        && a.StartUtc > windowStart && a.StartUtc <= windowEnd
                        && a.CreatedUtc <= a.StartUtc.AddHours(-hours)
                        && !db.ReminderLogs.Any(r => r.AppointmentId == a.Id && r.Kind == kind))
            .ToListAsync(ct);

        foreach (var appointment in due)
        {
            db.ReminderLogs.Add(new ReminderLog { AppointmentId = appointment.Id, Kind = kind, CreatedUtc = now });
            db.OutboxMessages.AddRange(BookingMessages.Reminder(
                new AppointmentMessageContext(appointment, shop.Settings.Name, shop.Settings.Phone,
                    appointment.Barber!.DisplayName, appointment.Service!.Name, links.UrlFor(appointment),
                    shop.TimeZone, shop.Settings.Address),
                kind, now));

            try
            {
                await db.SaveChangesAsync(ct); // log row and messages together, one appointment at a time
            }
            catch (DbUpdateException ex)
            {
                // Another instance queued this reminder first (primary key on the log). Skip it.
                logger.LogInformation(ex, "Reminder {Kind} for {AppointmentId} already queued", kind, appointment.Id);
                db.ChangeTracker.Clear();
            }
        }
    }
}
