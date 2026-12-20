using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Data;

/// <summary>
/// Serializes writes to one barber's appointments.
///
/// Why: when several transactions insert overlapping rows at the same moment, the exclusion
/// constraint makes each one wait for the others' uncommitted rows. Two such waits form a cycle,
/// PostgreSQL only notices after deadlock_timeout (1 s) and aborts one with 40P01.
/// Taking a per-barber advisory lock first makes those writers queue instead: the next one sees
/// the committed row and gets a clean 23P01 immediately. The constraint stays as the safety net.
/// </summary>
public static class BarberScheduleLock
{
    /// <summary>Blocks until this transaction owns the barber's lock. Released automatically on commit/rollback.</summary>
    public static async Task LockBarberScheduleAsync(this AppDbContext db, Guid barberId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The barber schedule lock must be taken inside a transaction.");
        }

        var key = BitConverter.ToInt64(barberId.ToByteArray(), 0);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", ct);
    }
}
