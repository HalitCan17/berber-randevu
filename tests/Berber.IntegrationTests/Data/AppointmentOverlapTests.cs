using Berber.Api.Data;
using Berber.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Berber.IntegrationTests.Data;

/// <summary>
/// The database itself must refuse two active appointments for the same barber
/// whose time ranges overlap (exclusion constraint "no_overlap").
/// Every test creates its own barber, so tests never see each other's data.
/// </summary>
[Collection("api")]
public sealed class AppointmentOverlapTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Ten = new(2030, 1, 7, 7, 0, 0, TimeSpan.Zero); // 10:00 Istanbul

    [Fact]
    public async Task Overlapping_booked_appointments_for_same_barber_are_rejected()
    {
        var (barberId, serviceId) = await SeedBarberAndServiceAsync();
        await InsertAsync(NewAppointment(barberId, serviceId, Ten, minutes: 30));

        var ex = await Assert.ThrowsAsync<DbUpdateException>(
            () => InsertAsync(NewAppointment(barberId, serviceId, Ten.AddMinutes(15), minutes: 30)));

        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.ExclusionViolation, pg.SqlState); // 23P01
    }

    [Fact]
    public async Task Back_to_back_appointments_are_allowed()
    {
        var (barberId, serviceId) = await SeedBarberAndServiceAsync();

        await InsertAsync(NewAppointment(barberId, serviceId, Ten, minutes: 30));
        await InsertAsync(NewAppointment(barberId, serviceId, Ten.AddMinutes(30), minutes: 30));

        Assert.Equal(2, await CountAsync(barberId));
    }

    [Fact]
    public async Task Cancelled_appointment_does_not_block_slot()
    {
        var (barberId, serviceId) = await SeedBarberAndServiceAsync();
        var cancelled = NewAppointment(barberId, serviceId, Ten, minutes: 30);
        cancelled.Status = AppointmentStatus.CancelledByCustomer;
        await InsertAsync(cancelled);

        await InsertAsync(NewAppointment(barberId, serviceId, Ten, minutes: 30));

        Assert.Equal(2, await CountAsync(barberId));
    }

    [Fact]
    public async Task Same_time_different_barbers_allowed()
    {
        var (barberA, serviceId) = await SeedBarberAndServiceAsync();
        var (barberB, _) = await SeedBarberAndServiceAsync();

        await InsertAsync(NewAppointment(barberA, serviceId, Ten, minutes: 30));
        await InsertAsync(NewAppointment(barberB, serviceId, Ten, minutes: 30));

        Assert.Equal(1, await CountAsync(barberA));
        Assert.Equal(1, await CountAsync(barberB));
    }

    [Fact]
    public async Task End_must_be_after_start()
    {
        var (barberId, serviceId) = await SeedBarberAndServiceAsync();

        var ex = await Assert.ThrowsAsync<DbUpdateException>(
            () => InsertAsync(NewAppointment(barberId, serviceId, Ten, minutes: 0)));

        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, pg.SqlState);
    }

    [Fact]
    public async Task Concurrent_inserts_only_one_succeeds()
    {
        var (barberId, serviceId) = await SeedBarberAndServiceAsync();
        using var start = new ManualResetEventSlim(false);

        var attempts = Enumerable.Range(0, 10).Select(_ => Task.Run(async () =>
        {
            start.Wait();
            try
            {
                await InsertAsync(NewAppointment(barberId, serviceId, Ten, minutes: 30));
                return (string?)null;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg)
            {
                return pg.SqlState;
            }
        })).ToList();

        start.Set();
        var results = await Task.WhenAll(attempts);

        Assert.Single(results, r => r is null);
        Assert.Equal(9, results.Count(r => r == PostgresErrorCodes.ExclusionViolation));
        Assert.Equal(1, await CountAsync(barberId));
    }

    // ---- helpers ----

    private async Task<(Guid BarberId, Guid ServiceId)> SeedBarberAndServiceAsync()
    {
        await using var db = factory.CreateDbContext();
        var barber = new Barber { Id = Guid.NewGuid(), DisplayName = "Test Berber", IsActive = true };
        var service = new Service
        {
            Id = Guid.NewGuid(), Name = "Saç Kesimi", DurationMinutes = 30, PriceTry = 300m, IsActive = true,
        };
        db.Barbers.Add(barber);
        db.Services.Add(service);
        db.BarberServices.Add(new BarberService { BarberId = barber.Id, ServiceId = service.Id });
        await db.SaveChangesAsync();
        return (barber.Id, service.Id);
    }

    private static Appointment NewAppointment(Guid barberId, Guid serviceId, DateTimeOffset startUtc, int minutes) => new()
    {
        Id = Guid.NewGuid(),
        BarberId = barberId,
        ServiceId = serviceId,
        StartUtc = startUtc,
        EndUtc = startUtc.AddMinutes(minutes),
        Status = AppointmentStatus.Booked,
        CustomerName = "Ali Kaya",
        CustomerPhone = "+905321234567",
        CustomerEmail = "ali@example.com",
        ManageTokenHash = Convert.ToHexString(Guid.NewGuid().ToByteArray()),
        CreatedUtc = DateTimeOffset.UtcNow,
    };

    private async Task InsertAsync(Appointment appointment)
    {
        await using var db = factory.CreateDbContext();
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
    }

    private async Task<int> CountAsync(Guid barberId)
    {
        await using var db = factory.CreateDbContext();
        return await db.Appointments.CountAsync(a => a.BarberId == barberId);
    }
}
