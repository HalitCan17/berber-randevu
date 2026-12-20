using Berber.Api.Data;
using Berber.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Scheduling;

/// <summary>Shop settings plus the resolved time zone, loaded once per request.</summary>
public sealed record ShopContext(ShopSettings Settings, TimeZoneInfo TimeZone)
{
    public DateOnly LocalDate(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZone).DateTime);

    /// <summary>The UTC range covering one local calendar day.</summary>
    public UtcRange DayRange(DateOnly day)
    {
        DateTimeOffset ToUtc(DateOnly d) =>
            new(TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(TimeOnly.MinValue), TimeZone), TimeSpan.Zero);
        return new UtcRange(ToUtc(day), ToUtc(day.AddDays(1)));
    }
}

/// <summary>Loads schedule data from the database into the plain inputs the slot calculator needs.</summary>
public sealed class ScheduleRepository(AppDbContext db)
{
    public async Task<ShopContext> GetShopAsync(CancellationToken ct)
    {
        var settings = await db.ShopSettings.AsNoTracking().SingleAsync(ct);
        return new ShopContext(settings, TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId));
    }

    /// <param name="ignoreAppointmentId">
    /// An appointment that should not count as busy — the one being rescheduled, so it may move
    /// into a range that overlaps its own current time.
    /// </param>
    public async Task<ScheduleInput> LoadAsync(
        ShopContext shop, Guid barberId, DateOnly day, CancellationToken ct, Guid? ignoreAppointmentId = null)
    {
        var range = shop.DayRange(day);

        var working = await db.WorkingHours.AsNoTracking()
            .Where(w => w.BarberId == barberId)
            .Select(w => new { w.DayOfWeek, w.Start, w.End })
            .ToListAsync(ct);

        var breaks = await db.BreakPeriods.AsNoTracking()
            .Where(b => b.BarberId == barberId)
            .Select(b => new { b.DayOfWeek, b.Start, b.End })
            .ToListAsync(ct);

        var timeOffs = await db.TimeOffs.AsNoTracking()
            .Where(t => t.BarberId == barberId && t.StartUtc < range.End && t.EndUtc > range.Start)
            .Select(t => new UtcRange(t.StartUtc, t.EndUtc))
            .ToListAsync(ct);

        var busy = await db.Appointments.AsNoTracking()
            .Where(a => a.BarberId == barberId && a.Status == AppointmentStatus.Booked
                        && a.StartUtc < range.End && a.EndUtc > range.Start
                        && a.Id != ignoreAppointmentId)
            .Select(a => new UtcRange(a.StartUtc, a.EndUtc))
            .ToListAsync(ct);

        var isHoliday = await db.ShopHolidays.AnyAsync(h => h.Date == day, ct);

        return new ScheduleInput
        {
            TimeZone = shop.TimeZone,
            WorkingHours = working
                .GroupBy(w => w.DayOfWeek)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<TimeWindow>)g.Select(w => new TimeWindow(w.Start, w.End)).ToList()),
            Breaks = breaks
                .GroupBy(b => b.DayOfWeek)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<TimeWindow>)g.Select(b => new TimeWindow(b.Start, b.End)).ToList()),
            TimeOffs = timeOffs,
            Busy = busy,
            Holidays = isHoliday ? new HashSet<DateOnly> { day } : new HashSet<DateOnly>(),
            MinLeadMinutes = shop.Settings.MinLeadMinutes,
            BookingHorizonDays = shop.Settings.BookingHorizonDays,
        };
    }

    /// <summary>Active barbers that offer the service.</summary>
    public Task<List<Barber>> BarbersOfferingAsync(Guid serviceId, CancellationToken ct) =>
        db.Barbers.AsNoTracking()
            .Where(b => b.IsActive && b.Services.Any(s => s.ServiceId == serviceId))
            .OrderBy(b => b.DisplayName)
            .ToListAsync(ct);

    /// <summary>Number of Booked appointments each barber has on the given local day.</summary>
    public async Task<Dictionary<Guid, int>> CountBookedPerBarberAsync(ShopContext shop, IEnumerable<Guid> barberIds, DateOnly day, CancellationToken ct)
    {
        var ids = barberIds.ToList();
        var range = shop.DayRange(day);
        var counts = await db.Appointments.AsNoTracking()
            .Where(a => ids.Contains(a.BarberId) && a.Status == AppointmentStatus.Booked
                        && a.StartUtc >= range.Start && a.StartUtc < range.End)
            .GroupBy(a => a.BarberId)
            .Select(g => new { BarberId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        return ids.ToDictionary(id => id, id => counts.FirstOrDefault(c => c.BarberId == id)?.Count ?? 0);
    }
}
