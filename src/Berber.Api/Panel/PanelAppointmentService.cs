using Berber.Api.Common;
using Berber.Api.Data;
using Berber.Api.Domain;
using Berber.Api.Notifications;
using Berber.Api.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Panel;

/// <summary>The staff side of appointments: calendar, status changes and bookings entered by hand.</summary>
public sealed class PanelAppointmentService(
    AppDbContext db, ScheduleRepository schedules, TimeProvider clock, ManageLinks links)
{
    /// <summary>Longest calendar range one request may ask for (a month view plus spill-over weeks).</summary>
    public const int MaxRangeDays = 62;

    public Task<List<PanelBarberResponse>> ListBarbersAsync(StaffMember staff, CancellationToken ct) =>
        db.Barbers.AsNoTracking()
            .Where(b => staff.IsOwner || b.Id == staff.BarberId)
            .OrderBy(b => b.DisplayName)
            .Select(b => new PanelBarberResponse(b.Id, b.DisplayName, b.IsActive))
            .ToListAsync(ct);

    public Task<List<PanelAppointmentResponse>> ListAsync(
        DateTimeOffset from, DateTimeOffset to, Guid? barberId, CancellationToken ct) =>
        Rows(db.Appointments
                .Where(a => a.StartUtc < to && a.EndUtc > from && (barberId == null || a.BarberId == barberId))
                .OrderBy(a => a.StartUtc)) // sort before projecting: EF can't sort by a record's ctor argument
            .ToListAsync(ct);

    public async Task<PanelOutcome> ChangeStatusAsync(
        StaffMember staff, Guid id, AppointmentStatus? target, CancellationToken ct)
    {
        var appointment = await db.Appointments
            .Include(a => a.Barber).Include(a => a.Service)
            .SingleOrDefaultAsync(a => a.Id == id, ct);
        if (appointment is null)
        {
            return new PanelOutcome.NotFound();
        }

        if (!staff.CanAccess(appointment.BarberId))
        {
            return new PanelOutcome.Forbidden();
        }

        if (target is not (AppointmentStatus.Completed or AppointmentStatus.NoShow or AppointmentStatus.CancelledByShop))
        {
            return new PanelOutcome.Invalid(new()
            {
                ["status"] = ["Durum Completed, NoShow veya CancelledByShop olmalÄ±."],
            });
        }

        var now = clock.GetUtcNow();
        var current = appointment.Status;
        if (current == target)
        {
            return new PanelOutcome.Ok(ToResponse(appointment));
        }

        // Allowed moves: Booked -> anything above; Completed <-> NoShow to correct a mistake.
        // Cancelled appointments are final: their slot may already belong to someone else.
        var allowed = current switch
        {
            AppointmentStatus.Booked => true,
            AppointmentStatus.Completed or AppointmentStatus.NoShow => target != AppointmentStatus.CancelledByShop,
            _ => false,
        };
        if (!allowed)
        {
            return new PanelOutcome.Conflict("invalid_transition", "Bu randevunun durumu artÄ±k deÄŸiÅŸtirilemez.");
        }

        if (target is AppointmentStatus.Completed or AppointmentStatus.NoShow && appointment.StartUtc > now)
        {
            return new PanelOutcome.Conflict("too_early",
                "Randevu saati gelmeden 'tamamlandÄ±' veya 'gelmedi' olarak iÅŸaretlenemez.");
        }

        appointment.Status = target.Value;
        if (target == AppointmentStatus.CancelledByShop && appointment.StartUtc > now)
        {
            // Only warn customers about appointments still ahead of them.
            var shop = await schedules.GetShopAsync(ct);
            db.OutboxMessages.AddRange(BookingMessages.CancelledByShop(Context(appointment, shop), now));
        }

        await db.SaveChangesAsync(ct); // status and messages together
        return new PanelOutcome.Ok(ToResponse(appointment));
    }

    public async Task<PanelOutcome> CreateManualAsync(StaffMember staff, ManualBookingRequest request, CancellationToken ct)
    {
        if (!staff.CanAccess(request.BarberId))
        {
            return new PanelOutcome.Forbidden();
        }

        var errors = new Dictionary<string, string[]>();
        var name = request.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 100)
        {
            errors["name"] = ["Ad soyad 2-100 karakter olmalÄ±."];
        }

        if (!PhoneNumber.TryNormalize(request.Phone, out var phone))
        {
            errors["phone"] = ["GeÃ§erli bir telefon numarasÄ± girin."];
        }

        string? email = null;
        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            if (EmailAddress.TryNormalize(request.Email, out var normalized))
            {
                email = normalized;
            }
            else
            {
                errors["email"] = ["GeÃ§erli bir e-posta adresi girin veya boÅŸ bÄ±rakÄ±n."];
            }
        }

        var service = await db.Services.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == request.ServiceId && s.IsActive, ct);
        if (service is null)
        {
            errors["serviceId"] = ["Hizmet bulunamadÄ±."];
        }

        var barber = service is null
            ? null
            : (await schedules.BarbersOfferingAsync(service.Id, ct)).FirstOrDefault(b => b.Id == request.BarberId);
        if (service is not null && barber is null)
        {
            errors["barberId"] = ["Bu berber seÃ§ilen hizmeti vermiyor ya da aktif deÄŸil."];
        }

        if (errors.Count > 0 || service is null || barber is null)
        {
            return new PanelOutcome.Invalid(errors);
        }

        // Staff know their day: a manual booking may fall outside the online grid or working hours.
        // Only a real clash with another appointment is refused (by the database constraint).
        var now = clock.GetUtcNow();
        var start = request.StartUtc.ToUniversalTime();
        var token = links.Create();
        var appointment = new Appointment
        {
            Id = Guid.NewGuid(),
            BarberId = barber.Id,
            ServiceId = service.Id,
            StartUtc = start,
            EndUtc = start.AddMinutes(service.DurationMinutes),
            Status = AppointmentStatus.Booked,
            CustomerName = name,
            CustomerPhone = phone,
            CustomerEmail = email,
            ManageTokenHash = token.Hash,
            ManageTokenProtected = token.Protected,
            WasAnyBarber = false,
            CreatedUtc = now,
        };

        var shop = await schedules.GetShopAsync(ct);
        db.Appointments.Add(appointment);
        if (start > now)
        {
            db.OutboxMessages.AddRange(BookingMessages.Confirmation(
                new AppointmentMessageContext(appointment, shop.Settings.Name, shop.Settings.Phone,
                    barber.DisplayName, service.Name, links.Url(token.Token), shop.TimeZone),
                now));
        }

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.LockBarberScheduleAsync(barber.Id, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsOverlap(ex))
        {
            return new PanelOutcome.Conflict("slot_taken", "Bu saatte berberin baÅŸka bir randevusu var.");
        }

        appointment.Barber = barber;
        appointment.Service = service;
        return new PanelOutcome.Ok(ToResponse(appointment));
    }

    private AppointmentMessageContext Context(Appointment a, ShopContext shop) =>
        new(a, shop.Settings.Name, shop.Settings.Phone, a.Barber!.DisplayName, a.Service!.Name, links.UrlFor(a), shop.TimeZone);

    private static IQueryable<PanelAppointmentResponse> Rows(IQueryable<Appointment> query) =>
        query.AsNoTracking().Select(a => new PanelAppointmentResponse(
            a.Id, a.BarberId, a.Barber!.DisplayName, a.ServiceId, a.Service!.Name, a.StartUtc, a.EndUtc, a.Status,
            a.CustomerName, a.CustomerPhone, a.CustomerEmail, a.WasAnyBarber));

    /// <summary>Requires Barber and Service to be loaded.</summary>
    public static PanelAppointmentResponse ToResponse(Appointment a) => new(
        a.Id, a.BarberId, a.Barber!.DisplayName, a.ServiceId, a.Service!.Name, a.StartUtc, a.EndUtc, a.Status,
        a.CustomerName, a.CustomerPhone, a.CustomerEmail, a.WasAnyBarber);
}
