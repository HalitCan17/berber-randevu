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
    public async Task Concurrent_raw_inserts_never_double_book()
    {
        // Without the barber lock, losers fail with either 23P01 (conflict) or 40P01 (deadlock victim):
        // PostgreSQL still guarantees that exactly one row wins.
        var (barberId, serviceId) = await SeedBarberAndServiceAsync();

        var results = await RaceAsync(InsertAsync, barberId, serviceId);

        Assert.Single(results, r => r is null);
        Assert.All(results.Where(r => r is not null), r =>
            Assert.Contains(r, new[] { PostgresErrorCodes.ExclusionViolation, PostgresErrorCodes.DeadlockDetected }));
        Assert.Equal(1, await CountAsync(barberId));
    }

    [Fact]
    public async Task Concurrent_locked_inserts_get_clean_conflicts_without_deadlocks()
    {
        var (barberId, serviceId) = await SeedBarberAndServiceAsync();
        var timer = System.Diagnostics.Stopwatch.StartNew();

        var results = await RaceAsync(InsertLockedAsync, barberId, serviceId);

        Assert.Single(results, r => r is null);
        Assert.Equal(9, results.Count(r => r == PostgresErrorCodes.ExclusionViolation)); // no 40P01 at all
        Assert.Equal(1, await CountAsync(barberId));
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(1), $"took {timer.Elapsed}"); // no deadlock_timeout waits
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

    /// <summary>Inserts the way the app does: inside a transaction holding the barber's schedule lock.</summary>
    private async Task InsertLockedAsync(Appointment appointment)
    {
        await using var db = factory.CreateDbContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.LockBarberScheduleAsync(appointment.BarberId, CancellationToken.None);
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    private async Task<string?[]> RaceAsync(Func<Appointment, Task> insert, Guid barberId, Guid serviceId)
    {
        using var start = new ManualResetEventSlim(false);
        var attempts = Enumerable.Range(0, 10).Select(_ => Task.Run(async () =>
        {
            start.Wait();
            try
            {
                await insert(NewAppointment(barberId, serviceId, Ten, minutes: 30));
                return (string?)null;
            }
            catch (Exception ex) when (SqlStateOf(ex) is { } sqlState)
            {
                return sqlState;
            }
        })).ToList();

        start.Set();
        return await Task.WhenAll(attempts);
    }

    /// <summary>
    /// The PostgreSQL error code anywhere in the exception chain. Npgsql's execution strategy wraps
    /// transient errors such as a deadlock (40P01) in an InvalidOperationException.
    /// </summary>
    private static string? SqlStateOf(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
        {
            if (ex is PostgresException pg) return pg.SqlState;
        }

        return null;
    }

    private async Task<int> CountAsync(Guid barberId)
    {
        await using var db = factory.CreateDbContext();
        return await db.Appointments.CountAsync(a => a.BarberId == barberId);
    }
}
