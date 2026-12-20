using Berber.Api.Common;
using Berber.Api.Data;
using Berber.Api.Domain;
using Berber.Api.Notifications;
using Berber.Api.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Berber.Api.Manage;

/// <summary>What a customer can do with the secret link from their confirmation message.</summary>
public sealed class ManageService(
    AppDbContext db, ScheduleRepository schedules, TimeProvider clock, IOptions<AppOptions> app)
{
    public async Task<ManageOutcome> GetAsync(string token, CancellationToken ct)
    {
        var appointment = await FindAsync(token, ct);
        if (appointment is null)
        {
            return new ManageOutcome.NotFound();
        }

        var shop = await schedules.GetShopAsync(ct);
        return new ManageOutcome.Ok(ToDetails(appointment, shop));
    }

    public async Task<ManageOutcome> CancelAsync(string token, CancellationToken ct)
    {
        var appointment = await FindAsync(token, ct);
        var shop = await schedules.GetShopAsync(ct);
        if (Check(appointment, shop) is { } refused)
        {
            return refused;
        }

        appointment!.Status = AppointmentStatus.CancelledByCustomer;
        db.OutboxMessages.AddRange(BookingMessages.CancelledByCustomer(MessageContext(appointment, shop, token), Now));
        await db.SaveChangesAsync(ct); // status change and messages in one transaction

        return new ManageOutcome.Ok(ToDetails(appointment, shop));
    }

    /// <summary>Free start times on a day for moving this appointment (its own current time counts as free).</summary>
    public async Task<List<ManageSlotResponse>?> GetSlotsAsync(string token, DateOnly day, CancellationToken ct)
    {
        var appointment = await FindAsync(token, ct);
        if (appointment is null)
        {
            return null;
        }

        var shop = await schedules.GetShopAsync(ct);
        var starts = new SortedSet<DateTimeOffset>();
        foreach (var barber in await CandidateBarbersAsync(appointment, ct))
        {
            starts.UnionWith(await FreeSlotsAsync(shop, appointment, barber.Id, day, ct));
        }

        return starts.Select(s => new ManageSlotResponse(s)).ToList();
    }

    public async Task<ManageOutcome> RescheduleAsync(string token, DateTimeOffset newStart, CancellationToken ct)
    {
        var appointment = await FindAsync(token, ct);
        var shop = await schedules.GetShopAsync(ct);
        if (Check(appointment, shop) is { } refused)
        {
            return refused;
        }

        var start = newStart.ToUniversalTime();
        var day = shop.LocalDate(start);

        // Specific barber: stays with that barber. "Any barber": the current one if free, otherwise
        // the least busy barber who is free and offers the service.
        var free = new List<Barber>();
        foreach (var barber in await CandidateBarbersAsync(appointment!, ct))
        {
            if ((await FreeSlotsAsync(shop, appointment!, barber.Id, day, ct)).Contains(start))
            {
                free.Add(barber);
            }
        }

        if (free.Count == 0)
        {
            return new ManageOutcome.SlotTaken();
        }

        var target = free.FirstOrDefault(b => b.Id == appointment!.BarberId);
        if (target is null)
        {
            var loads = await schedules.CountBookedPerBarberAsync(shop, free.Select(b => b.Id), day, ct);
            var chosenId = BarberAssigner.Choose(loads.Select(kv => new BarberLoad(kv.Key, kv.Value)).ToList(), Random.Shared);
            target = free.Single(b => b.Id == chosenId);
        }

        var oldBarberId = appointment!.BarberId;
        // Point the navigation (not just the FK) at the tracked target barber, so EF sees one consistent change.
        appointment.Barber = await db.Barbers.SingleAsync(b => b.Id == target.Id, ct);
        appointment.StartUtc = start;
        appointment.EndUtc = start.AddMinutes(appointment.Service!.DurationMinutes);
        db.OutboxMessages.AddRange(BookingMessages.Rescheduled(
            MessageContext(appointment, shop, token, target.DisplayName), Now));
        // Reminders already sent were for the old time; the new time gets its own.
        db.ReminderLogs.RemoveRange(await db.ReminderLogs.Where(r => r.AppointmentId == appointment.Id).ToListAsync(ct));

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Lock both schedules in a fixed order, so two opposite moves can never deadlock.
            foreach (var barberId in new[] { oldBarberId, target.Id }.Distinct().Order())
            {
                await db.LockBarberScheduleAsync(barberId, ct);
            }

            // Re-check under the lock, in case a schedule change committed in the meantime.
            if (!(await FreeSlotsAsync(shop, appointment, target.Id, day, ct)).Contains(start))
            {
                return new ManageOutcome.SlotTaken();
            }

            await db.SaveChangesAsync(ct); // updated in place: the old range never blocks the new one
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsOverlap(ex))
        {
            return new ManageOutcome.SlotTaken();
        }

        return new ManageOutcome.Ok(ToDetails(appointment, shop));
    }

    // ---- helpers ----

    private DateTimeOffset Now => clock.GetUtcNow();

    private Task<Appointment?> FindAsync(string token, CancellationToken ct)
    {
        var hash = TokenService.Hash(token);
        return db.Appointments
            .Include(a => a.Barber)
            .Include(a => a.Service)
            .SingleOrDefaultAsync(a => a.ManageTokenHash == hash, ct);
    }

    /// <summary>Why this appointment may not be changed right now, or null if it may.</summary>
    private ManageOutcome? Check(Appointment? appointment, ShopContext shop) => appointment switch
    {
        null => new ManageOutcome.NotFound(),
        { Status: not AppointmentStatus.Booked } => new ManageOutcome.NotActive(),
        _ when !CanChange(appointment, shop) =>
            new ManageOutcome.CutoffPassed(shop.Settings.CancellationCutoffHours, shop.Settings.Phone),
        _ => null,
    };

    private bool CanChange(Appointment appointment, ShopContext shop) =>
        appointment.Status == AppointmentStatus.Booked
        && Now <= appointment.StartUtc.AddHours(-shop.Settings.CancellationCutoffHours);

    private async Task<List<Barber>> CandidateBarbersAsync(Appointment appointment, CancellationToken ct)
    {
        var offering = await schedules.BarbersOfferingAsync(appointment.ServiceId, ct);
        return appointment.WasAnyBarber
            ? offering
            : offering.Where(b => b.Id == appointment.BarberId).ToList();
    }

    private async Task<IReadOnlyList<DateTimeOffset>> FreeSlotsAsync(
        ShopContext shop, Appointment appointment, Guid barberId, DateOnly day, CancellationToken ct)
    {
        var input = await schedules.LoadAsync(shop, barberId, day, ct, ignoreAppointmentId: appointment.Id);
        return SlotCalculator.GetSlots(input, day, appointment.Service!.DurationMinutes, Now);
    }

    private AppointmentMessageContext MessageContext(
        Appointment appointment, ShopContext shop, string token, string? barberName = null) =>
        new(appointment, shop.Settings.Name, shop.Settings.Phone, barberName ?? appointment.Barber!.DisplayName,
            appointment.Service!.Name, app.Value.ManageUrl(token), shop.TimeZone);

    private ManageDetailsResponse ToDetails(Appointment a, ShopContext shop) => new(
        a.Id, a.Status, a.StartUtc, a.EndUtc,
        a.ServiceId, a.Service!.Name,
        a.BarberId, a.Barber!.DisplayName,
        a.WasAnyBarber, a.CustomerName,
        CanChange(a, shop), shop.Settings.CancellationCutoffHours, shop.Settings.Phone);
}
