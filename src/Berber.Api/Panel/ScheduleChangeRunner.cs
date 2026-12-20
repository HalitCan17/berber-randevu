using Berber.Api.Common;
using Berber.Api.Data;
using Berber.Api.Domain;
using Berber.Api.Notifications;
using Berber.Api.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Panel;

/// <summary>
/// Applies a schedule change safely when it may strand existing bookings:
/// <list type="number">
/// <item>Locks the affected barbers' schedules, so no booking can slip in while we decide.</item>
/// <item>Finds the upcoming bookings that would no longer fit.</item>
/// <item>If there are some and the caller has not confirmed, changes nothing and returns them.</item>
/// <item>Otherwise applies the change, cancels those bookings and queues the customer messages,
///       all in one transaction.</item>
/// </list>
/// </summary>
public sealed class ScheduleChangeRunner(
    AppDbContext db, ScheduleRepository schedules, TimeProvider clock, ManageLinks links)
{
    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>Upcoming Booked appointments of the barbers, tracked, with barber and service loaded.</summary>
    public Task<List<Appointment>> UpcomingAsync(IReadOnlyCollection<Guid> barberIds, CancellationToken ct)
    {
        var now = Now;
        return db.Appointments
            .Include(a => a.Barber).Include(a => a.Service)
            .Where(a => barberIds.Contains(a.BarberId) && a.Status == AppointmentStatus.Booked && a.StartUtc > now)
            .OrderBy(a => a.StartUtc)
            .ToListAsync(ct);
    }

    /// <param name="barberIds">Barbers whose schedules the change touches.</param>
    /// <param name="findConflicts">Bookings the change would strand (run after the locks are held).</param>
    /// <param name="apply">Makes the change on the tracked context; returns the new item's id, if any.</param>
    public async Task<ChangeOutcome> RunAsync(
        IEnumerable<Guid> barberIds,
        Func<CancellationToken, Task<List<Appointment>>> findConflicts,
        Func<Guid?> apply,
        bool cancelConflicts,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Fixed lock order, so two changes touching the same barbers can never deadlock.
        foreach (var barberId in barberIds.Distinct().Order())
        {
            await db.LockBarberScheduleAsync(barberId, ct);
        }

        var conflicts = await findConflicts(ct);
        if (conflicts.Count > 0 && !cancelConflicts)
        {
            return new ChangeOutcome.Conflicts(conflicts.Select(PanelAppointmentService.ToResponse).ToList());
        }

        var id = apply();

        if (conflicts.Count > 0)
        {
            var shop = await schedules.GetShopAsync(ct);
            var now = Now;
            foreach (var appointment in conflicts)
            {
                appointment.Status = AppointmentStatus.CancelledByShop;
                db.OutboxMessages.AddRange(BookingMessages.CancelledByShop(
                    new AppointmentMessageContext(appointment, shop.Settings.Name, shop.Settings.Phone,
                        appointment.Barber!.DisplayName, appointment.Service!.Name, links.UrlFor(appointment), shop.TimeZone),
                    now));
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new ChangeOutcome.Applied(id, conflicts.Select(a => a.Id).ToList());
    }
}
