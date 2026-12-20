using Berber.Api.Data;
using Berber.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Panel;

public sealed class StatsService(AppDbContext db)
{
    public const int MaxRangeDays = 366;

    /// <summary>
    /// Figures for appointments starting in [from, to). A single shop has at most a few thousand
    /// appointments a year, so rows are fetched once and summarised in memory.
    /// </summary>
    public async Task<StatsResponse> GetAsync(DateTimeOffset from, DateTimeOffset to, Guid? barberId, CancellationToken ct)
    {
        var rows = await db.Appointments.AsNoTracking()
            .Where(a => a.StartUtc >= from && a.StartUtc < to && (barberId == null || a.BarberId == barberId))
            .Select(a => new
            {
                a.Status, a.BarberId, BarberName = a.Barber!.DisplayName,
                a.ServiceId, ServiceName = a.Service!.Name, a.Service.PriceTry,
            })
            .ToListAsync(ct);

        int Count(AppointmentStatus s) => rows.Count(r => r.Status == s);
        var completed = Count(AppointmentStatus.Completed);
        var noShow = Count(AppointmentStatus.NoShow);
        var happened = rows.Where(r => r.Status is not (AppointmentStatus.CancelledByCustomer or AppointmentStatus.CancelledByShop));

        return new StatsResponse(
            Total: rows.Count,
            Completed: completed,
            NoShow: noShow,
            CancelledByCustomer: Count(AppointmentStatus.CancelledByCustomer),
            CancelledByShop: Count(AppointmentStatus.CancelledByShop),
            Upcoming: Count(AppointmentStatus.Booked),
            NoShowRate: completed + noShow == 0 ? 0 : (double)noShow / (completed + noShow),
            RevenueTry: rows.Where(r => r.Status == AppointmentStatus.Completed).Sum(r => r.PriceTry),
            TopServices: happened
                .GroupBy(r => (r.ServiceId, r.ServiceName))
                .Select(g => new TopServiceStat(g.Key.ServiceId, g.Key.ServiceName, g.Count()))
                .OrderByDescending(s => s.Count).ThenBy(s => s.Name)
                .Take(5).ToList(),
            PerBarber: rows
                .GroupBy(r => (r.BarberId, r.BarberName))
                .Select(g => new BarberStat(g.Key.BarberId, g.Key.BarberName, g.Count(),
                    g.Count(r => r.Status == AppointmentStatus.Completed),
                    g.Count(r => r.Status == AppointmentStatus.NoShow)))
                .OrderByDescending(b => b.Total).ThenBy(b => b.Name)
                .ToList());
    }
}
