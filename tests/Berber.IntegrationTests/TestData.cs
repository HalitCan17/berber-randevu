using Berber.Api.Domain;

namespace Berber.IntegrationTests;

/// <summary>
/// Seeds isolated data for one test. Every call creates new rows with fresh ids,
/// so tests sharing the database never interfere with each other.
/// </summary>
public static class TestData
{
    public static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    /// <summary>A day safely inside the booking horizon and past the minimum lead time.</summary>
    public static DateOnly BookingDay =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Istanbul).DateTime).AddDays(3);

    /// <summary>Wall-clock time in Istanbul on <see cref="BookingDay"/>, as a UTC instant.</summary>
    public static DateTimeOffset At(string hhmm) => At(BookingDay, hhmm);

    public static DateTimeOffset At(DateOnly day, string hhmm) =>
        new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.Parse(hhmm)), Istanbul), TimeSpan.Zero);

    public static string RandomPhone() => $"+90532{Random.Shared.Next(0, 10_000_000):D7}";

    public static async Task<Service> SeedServiceAsync(ApiFactory factory, int durationMinutes = 30, bool active = true)
    {
        await using var db = factory.CreateDbContext();
        var service = new Service
        {
            Id = Guid.NewGuid(),
            Name = $"Hizmet {Guid.NewGuid():N}"[..20],
            DurationMinutes = durationMinutes,
            PriceTry = 300m,
            IsActive = active,
        };
        db.Services.Add(service);
        await db.SaveChangesAsync();
        return service;
    }

    /// <summary>A barber working 09:00-18:00 every day of the week, offering the given services.</summary>
    public static async Task<Barber> SeedBarberAsync(ApiFactory factory, Guid[] serviceIds, bool active = true)
    {
        await using var db = factory.CreateDbContext();
        var barber = new Barber { Id = Guid.NewGuid(), DisplayName = $"Berber {Random.Shared.Next(1000)}", IsActive = active };
        db.Barbers.Add(barber);
        foreach (var serviceId in serviceIds)
        {
            db.BarberServices.Add(new BarberService { BarberId = barber.Id, ServiceId = serviceId });
        }

        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            db.WorkingHours.Add(new WorkingHours
            {
                Id = Guid.NewGuid(), BarberId = barber.Id, DayOfWeek = day,
                Start = new TimeOnly(9, 0), End = new TimeOnly(18, 0),
            });
        }

        await db.SaveChangesAsync();
        return barber;
    }

    public static async Task<Appointment> SeedAppointmentAsync(
        ApiFactory factory, Guid barberId, Guid serviceId, DateTimeOffset startUtc, int minutes = 30, string? phone = null,
        string? manageToken = null, DateTimeOffset? createdUtc = null)
    {
        await using var db = factory.CreateDbContext();
        var appointment = new Appointment
        {
            Id = Guid.NewGuid(),
            BarberId = barberId,
            ServiceId = serviceId,
            StartUtc = startUtc,
            EndUtc = startUtc.AddMinutes(minutes),
            Status = AppointmentStatus.Booked,
            CustomerName = "Mevcut Müşteri",
            CustomerPhone = phone ?? RandomPhone(),
            CustomerEmail = "mevcut@example.com",
            ManageTokenHash = manageToken is null
                ? Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")
                : Berber.Api.Common.TokenService.Hash(manageToken),
            CreatedUtc = createdUtc ?? DateTimeOffset.UtcNow,
        };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        return appointment;
    }
}
