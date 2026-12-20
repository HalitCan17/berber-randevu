using Berber.Api.Common;
using Berber.Api.Data;
using Berber.Api.Domain;
using Berber.Api.Notifications;
using Berber.Api.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Booking;

public sealed class BookingService(
    AppDbContext db, ScheduleRepository schedules, TimeProvider clock, ManageLinks links)
{
    /// <summary>A phone number may hold at most this many upcoming Booked appointments.</summary>
    public const int MaxUpcomingPerPhone = 2;

    public async Task<ShopInfoResponse> GetShopAsync(CancellationToken ct)
    {
        var s = (await schedules.GetShopAsync(ct)).Settings;
        return new ShopInfoResponse(s.Name, s.Address, s.Phone, s.TimeZoneId, s.CancellationCutoffHours, s.BookingHorizonDays);
    }

    /// <summary>Active services that at least one active barber offers.</summary>
    public Task<List<ServiceResponse>> ListServicesAsync(CancellationToken ct) =>
        db.Services.AsNoTracking()
            .Where(s => s.IsActive && db.BarberServices.Any(bs =>
                bs.ServiceId == s.Id && db.Barbers.Any(b => b.Id == bs.BarberId && b.IsActive)))
            .OrderBy(s => s.Name)
            .Select(s => new ServiceResponse(s.Id, s.Name, s.DurationMinutes, s.PriceTry))
            .ToListAsync(ct);

    public async Task<List<BarberResponse>> ListBarbersAsync(Guid serviceId, CancellationToken ct) =>
        (await schedules.BarbersOfferingAsync(serviceId, ct))
        .Select(b => new BarberResponse(b.Id, b.DisplayName))
        .ToList();

    /// <param name="barberId">A specific barber, or null for any barber.</param>
    /// <returns>Null when the service does not exist or is inactive.</returns>
    public async Task<List<SlotResponse>?> GetSlotsAsync(Guid serviceId, Guid? barberId, DateOnly day, CancellationToken ct)
    {
        var service = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serviceId && s.IsActive, ct);
        if (service is null)
        {
            return null;
        }

        var shop = await schedules.GetShopAsync(ct);
        var barbers = (await schedules.BarbersOfferingAsync(serviceId, ct))
            .Where(b => barberId is null || b.Id == barberId)
            .ToList();

        var byStart = new SortedDictionary<DateTimeOffset, List<Guid>>();
        foreach (var barber in barbers)
        {
            foreach (var start in await FreeSlotsAsync(shop, barber.Id, day, service.DurationMinutes, ct))
            {
                if (!byStart.TryGetValue(start, out var ids))
                {
                    byStart[start] = ids = [];
                }

                ids.Add(barber.Id);
            }
        }

        return byStart.Select(kv => new SlotResponse(kv.Key, kv.Value)).ToList();
    }

    public async Task<BookingOutcome> BookAsync(BookingRequest request, CancellationToken ct)
    {
        var errors = Validate(request, out var name, out var phone, out var email);
        var service = await db.Services.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == request.ServiceId && s.IsActive, ct);
        if (service is null)
        {
            errors["serviceId"] = ["Hizmet bulunamadı."];
        }

        var offering = service is null ? [] : await schedules.BarbersOfferingAsync(service.Id, ct);
        if (request.BarberId is { } wanted && offering.All(b => b.Id != wanted))
        {
            errors["barberId"] = ["Bu berber seçilen hizmeti vermiyor."];
        }

        if (errors.Count > 0 || service is null)
        {
            return new BookingOutcome.Invalid(errors);
        }

        var shop = await schedules.GetShopAsync(ct);
        var now = clock.GetUtcNow();
        var start = request.StartUtc.ToUniversalTime();
        var day = shop.LocalDate(start);

        // 1. Which candidate barbers really have this exact start time free? (Also rejects
        //    times outside working hours or off the 15-minute grid.)
        var candidates = request.BarberId is { } id ? offering.Where(b => b.Id == id).ToList() : offering;
        var free = new List<Barber>();
        foreach (var barber in candidates)
        {
            if ((await FreeSlotsAsync(shop, barber.Id, day, service.DurationMinutes, ct)).Contains(start))
            {
                free.Add(barber);
            }
        }

        if (free.Count == 0)
        {
            return new BookingOutcome.SlotTaken();
        }

        // 2. Abuse guard: limited number of upcoming appointments per phone number.
        var upcoming = await db.Appointments.CountAsync(
            a => a.CustomerPhone == phone && a.Status == AppointmentStatus.Booked && a.StartUtc > now, ct);
        if (upcoming >= MaxUpcomingPerPhone)
        {
            return new BookingOutcome.LimitReached(MaxUpcomingPerPhone);
        }

        // 3. Pick the barber: the requested one, or the least busy free one that day.
        var chosen = free[0];
        if (free.Count > 1)
        {
            var loads = await schedules.CountBookedPerBarberAsync(shop, free.Select(f => f.Id), day, ct);
            var chosenId = BarberAssigner.Choose(loads.Select(kv => new BarberLoad(kv.Key, kv.Value)).ToList(), Random.Shared);
            chosen = free.Single(b => b.Id == chosenId);
        }

        var token = links.Create();
        var appointment = new Appointment
        {
            Id = Guid.NewGuid(),
            BarberId = chosen.Id,
            ServiceId = service.Id,
            StartUtc = start,
            EndUtc = start.AddMinutes(service.DurationMinutes),
            Status = AppointmentStatus.Booked,
            CustomerName = name,
            CustomerPhone = phone,
            CustomerEmail = email,
            ManageTokenHash = token.Hash,
            ManageTokenProtected = token.Protected,
            WasAnyBarber = request.BarberId is null,
            CreatedUtc = now,
        };

        // 4. Appointment and its confirmation messages are saved in ONE transaction:
        //    either both exist or neither does.
        db.Appointments.Add(appointment);
        db.OutboxMessages.AddRange(BookingMessages.Confirmation(
            new AppointmentMessageContext(appointment, shop.Settings.Name, shop.Settings.Phone, chosen.DisplayName,
                service.Name, links.Url(token.Token), shop.TimeZone),
            now));

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.LockBarberScheduleAsync(chosen.Id, ct);

            // Re-check under the lock: a schedule change (time off, holiday...) may have committed
            // between our first check and now. Those changes take the same lock, so this read is final.
            if (!(await FreeSlotsAsync(shop, chosen.Id, day, service.DurationMinutes, ct)).Contains(start))
            {
                return new BookingOutcome.SlotTaken();
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsOverlap(ex))
        {
            // Someone else took this slot between our check and our insert; the database refused ours.
            return new BookingOutcome.SlotTaken();
        }

        return new BookingOutcome.Created(new BookingResponse(
            appointment.Id, token.Token, appointment.StartUtc, appointment.EndUtc, chosen.DisplayName, service.Name));
    }

    private async Task<IReadOnlyList<DateTimeOffset>> FreeSlotsAsync(
        ShopContext shop, Guid barberId, DateOnly day, int durationMinutes, CancellationToken ct)
    {
        var input = await schedules.LoadAsync(shop, barberId, day, ct);
        return SlotCalculator.GetSlots(input, day, durationMinutes, clock.GetUtcNow());
    }

    private static Dictionary<string, string[]> Validate(
        BookingRequest request, out string name, out string phone, out string email)
    {
        var errors = new Dictionary<string, string[]>();

        name = request.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 100)
        {
            errors["name"] = ["Ad soyad 2-100 karakter olmalı."];
        }

        if (!PhoneNumber.TryNormalize(request.Phone, out phone))
        {
            errors["phone"] = ["Geçerli bir telefon numarası girin."];
        }

        if (!EmailAddress.TryNormalize(request.Email, out email))
        {
            errors["email"] = ["Geçerli bir e-posta adresi girin."];
        }

        if (!request.KvkkConsent)
        {
            errors["kvkkConsent"] = ["Devam etmek için aydınlatma metnini onaylamalısınız."];
        }

        return errors;
    }
}
