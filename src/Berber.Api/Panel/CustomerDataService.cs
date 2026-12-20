using Berber.Api.Data;
using Berber.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Panel;

/// <summary>
/// KVKK: removes a customer's personal data. Appointment rows stay (the shop's statistics need them)
/// but no longer say who the customer was.
/// </summary>
public sealed class CustomerDataService(AppDbContext db, TimeProvider clock)
{
    public const string AnonymizedName = "Silinmiş müşteri";

    /// <summary>Clears the personal fields of one appointment.</summary>
    public static void Anonymize(Appointment a, DateTimeOffset nowUtc)
    {
        a.CustomerName = AnonymizedName;
        a.CustomerPhone = "";
        a.CustomerEmail = null;
        a.ManageTokenProtected = null;
        a.AnonymizedUtc = nowUtc;
    }

    /// <summary>
    /// Deletes everything known about the customer with this (normalized) phone number: their
    /// appointments are anonymized, upcoming ones cancelled (we can no longer reach them) and every
    /// message addressed to them, sent or not, is deleted.
    /// </summary>
    public async Task<AnonymizeResponse> AnonymizeByPhoneAsync(string phone, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var appointments = await db.Appointments.Where(a => a.CustomerPhone == phone).ToListAsync(ct);
        var ids = appointments.Select(a => a.Id).ToList();
        var addresses = appointments.Select(a => a.CustomerEmail).OfType<string>().Append(phone).Distinct().ToList();

        await db.OutboxMessages
            .Where(m => addresses.Contains(m.To) || (m.AppointmentId != null && ids.Contains(m.AppointmentId.Value)))
            .ExecuteDeleteAsync(ct);

        var cancelled = 0;
        foreach (var appointment in appointments)
        {
            if (appointment.Status == AppointmentStatus.Booked && appointment.StartUtc > now)
            {
                appointment.Status = AppointmentStatus.CancelledByShop;
                cancelled++;
            }

            Anonymize(appointment, now);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new AnonymizeResponse(appointments.Count, cancelled);
    }
}
