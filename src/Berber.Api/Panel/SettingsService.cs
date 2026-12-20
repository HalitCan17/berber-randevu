using Berber.Api.Data;
using Berber.Api.Domain;
using Berber.Api.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Panel;

/// <summary>The owner's settings screens: services, shop rules, barber profiles, schedules, time off, holidays.</summary>
public sealed class SettingsService(AppDbContext db, ScheduleRepository schedules, ScheduleChangeRunner runner)
{
    public const int MaxTimeOffDays = 90;

    // ---- services ----

    public Task<List<ServiceAdminResponse>> ListServicesAsync(CancellationToken ct) =>
        db.Services.AsNoTracking()
            .OrderByDescending(s => s.IsActive).ThenBy(s => s.Name)
            .Select(s => new ServiceAdminResponse(s.Id, s.Name, s.DurationMinutes, s.PriceTry, s.IsActive))
            .ToListAsync(ct);

    public async Task<(ServiceAdminResponse? Service, Dictionary<string, string[]> Errors)> SaveServiceAsync(
        Guid? id, ServiceRequest request, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var name = request.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 120)
        {
            errors["name"] = ["Hizmet adı 2-120 karakter olmalı."];
        }

        if (request.DurationMinutes is < 5 or > 480 || request.DurationMinutes % 5 != 0)
        {
            errors["durationMinutes"] = ["Süre 5 ile 480 dakika arasında ve 5'in katı olmalı."];
        }

        if (request.PriceTry is < 0 or > 100_000 || decimal.Round(request.PriceTry, 2) != request.PriceTry)
        {
            errors["priceTry"] = ["Fiyat 0 ile 100.000 TL arasında olmalı (en fazla 2 ondalık)."];
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        Service? service;
        if (id is null)
        {
            service = new Service { Id = Guid.NewGuid(), Name = name };
            db.Services.Add(service);
        }
        else if ((service = await db.Services.FindAsync([id.Value], ct)) is null)
        {
            return (null, errors); // not found: no errors and no service
        }

        service.Name = name;
        service.DurationMinutes = request.DurationMinutes;
        service.PriceTry = request.PriceTry;
        service.IsActive = request.IsActive;
        await db.SaveChangesAsync(ct);
        return (new ServiceAdminResponse(service.Id, service.Name, service.DurationMinutes, service.PriceTry, service.IsActive), errors);
    }

    // ---- shop ----

    public async Task<ShopSettingsDto> GetShopAsync(CancellationToken ct)
    {
        var s = (await schedules.GetShopAsync(ct)).Settings;
        return new ShopSettingsDto(s.Name, s.Address, s.Phone, s.TimeZoneId, s.CancellationCutoffHours,
            s.BookingHorizonDays, s.MinLeadMinutes, s.RetentionMonths);
    }

    public async Task<Dictionary<string, string[]>> UpdateShopAsync(ShopSettingsDto request, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var name = request.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 120)
        {
            errors["name"] = ["Dükkân adı 2-120 karakter olmalı."];
        }

        if (request.Address?.Trim().Length > 300)
        {
            errors["address"] = ["Adres en fazla 300 karakter olabilir."];
        }

        if (request.Phone?.Trim().Length > 32)
        {
            errors["phone"] = ["Telefon en fazla 32 karakter olabilir."];
        }

        if (string.IsNullOrWhiteSpace(request.TimeZoneId)
            || !TimeZoneInfo.TryFindSystemTimeZoneById(request.TimeZoneId, out _))
        {
            errors["timeZoneId"] = ["Geçerli bir saat dilimi girin (ör. Europe/Istanbul)."];
        }

        Check(request.CancellationCutoffHours, 0, 72, "cancellationCutoffHours", "İptal süresi 0-72 saat olmalı.");
        Check(request.BookingHorizonDays, 1, 365, "bookingHorizonDays", "Randevu ufku 1-365 gün olmalı.");
        Check(request.MinLeadMinutes, 0, 1440, "minLeadMinutes", "En erken randevu süresi 0-1440 dakika olmalı.");
        Check(request.RetentionMonths, 1, 120, "retentionMonths", "Saklama süresi 1-120 ay olmalı.");
        if (errors.Count > 0)
        {
            return errors;
        }

        var s = await db.ShopSettings.SingleAsync(ct);
        s.Name = name;
        s.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        s.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        s.TimeZoneId = request.TimeZoneId!;
        s.CancellationCutoffHours = request.CancellationCutoffHours;
        s.BookingHorizonDays = request.BookingHorizonDays;
        s.MinLeadMinutes = request.MinLeadMinutes;
        s.RetentionMonths = request.RetentionMonths;
        await db.SaveChangesAsync(ct);
        return errors;

        void Check(int value, int min, int max, string field, string message)
        {
            if (value < min || value > max)
            {
                errors[field] = [message];
            }
        }
    }

    // ---- barber profile ----

    public async Task<(BarberDetailResponse? Barber, bool Forbidden)> GetBarberAsync(StaffMember staff, Guid id, CancellationToken ct)
    {
        if (!staff.CanAccess(id))
        {
            return (null, true);
        }

        var now = runner.Now;
        var barber = await db.Barbers.AsNoTracking()
            .Include(b => b.Services).Include(b => b.WorkingHours).Include(b => b.Breaks)
            .Include(b => b.TimeOffs.Where(t => t.EndUtc > now))
            .AsSplitQuery()
            .SingleOrDefaultAsync(b => b.Id == id, ct);
        if (barber is null)
        {
            return (null, false);
        }

        static List<WindowDto> Sorted(IEnumerable<WindowDto> w) => w.OrderBy(x => x.DayOfWeek).ThenBy(x => x.Start).ToList();
        return (new BarberDetailResponse(
            barber.Id, barber.DisplayName, barber.IsActive, barber.UserId is not null,
            barber.Services.Select(s => s.ServiceId).ToList(),
            Sorted(barber.WorkingHours.Select(w => new WindowDto(w.DayOfWeek, w.Start, w.End))),
            Sorted(barber.Breaks.Select(b => new WindowDto(b.DayOfWeek, b.Start, b.End))),
            barber.TimeOffs.OrderBy(t => t.StartUtc).Select(t => new TimeOffResponse(t.Id, t.StartUtc, t.EndUtc, t.Reason)).ToList()),
            false);
    }

    public async Task<ChangeOutcome> UpdateBarberAsync(Guid id, BarberUpdateRequest request, bool cancelConflicts, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var name = request.DisplayName?.Trim() ?? "";
        if (name.Length is < 2 or > 80)
        {
            errors["displayName"] = ["Görünen ad 2-80 karakter olmalı."];
        }

        var serviceIds = (request.ServiceIds ?? []).Distinct().ToList();
        if (await db.Services.CountAsync(s => serviceIds.Contains(s.Id), ct) != serviceIds.Count)
        {
            errors["serviceIds"] = ["Hizmetlerden biri bulunamadı."];
        }

        if (errors.Count > 0)
        {
            return new ChangeOutcome.Invalid(errors);
        }

        var barber = await db.Barbers.Include(b => b.Services).SingleOrDefaultAsync(b => b.Id == id, ct);
        if (barber is null)
        {
            return new ChangeOutcome.NotFound();
        }

        return await runner.RunAsync([id],
            async c => (await runner.UpcomingAsync([id], c))
                // A deactivated barber keeps no bookings; otherwise only those for services they stop offering.
                .Where(a => !request.IsActive || !serviceIds.Contains(a.ServiceId)).ToList(),
            () =>
            {
                barber.DisplayName = name;
                barber.IsActive = request.IsActive;
                barber.Services.RemoveAll(s => !serviceIds.Contains(s.ServiceId));
                foreach (var serviceId in serviceIds.Where(sid => barber.Services.All(s => s.ServiceId != sid)))
                {
                    barber.Services.Add(new BarberService { BarberId = id, ServiceId = serviceId });
                }

                return null;
            },
            cancelConflicts, ct);
    }

    // ---- weekly schedule ----

    public async Task<ChangeOutcome> SetScheduleAsync(
        StaffMember staff, Guid id, ScheduleRequest request, bool cancelConflicts, CancellationToken ct)
    {
        if (!staff.CanAccess(id))
        {
            return new ChangeOutcome.Forbidden();
        }

        var errors = new Dictionary<string, string[]>();
        var working = request.WorkingHours ?? [];
        var breaks = request.Breaks ?? [];
        ValidateWindows(working, "workingHours", errors);
        ValidateWindows(breaks, "breaks", errors);
        if (errors.Count > 0)
        {
            return new ChangeOutcome.Invalid(errors);
        }

        if (!await db.Barbers.AnyAsync(b => b.Id == id, ct))
        {
            return new ChangeOutcome.NotFound();
        }

        var shop = await schedules.GetShopAsync(ct);
        return await runner.RunAsync([id],
            async c =>
            {
                var before = await schedules.LoadRulesAsync(shop, id, runner.Now, c);
                var after = before with
                {
                    WorkingHours = ScheduleRepository.Weekly(working.Select(w => (w.DayOfWeek, new TimeWindow(w.Start, w.End)))),
                    Breaks = ScheduleRepository.Weekly(breaks.Select(b => (b.DayOfWeek, new TimeWindow(b.Start, b.End)))),
                };
                // Only bookings that fit the old schedule and not the new one: a booking staff
                // deliberately placed outside hours was never inside them, so this change doesn't strand it.
                return (await runner.UpcomingAsync([id], c))
                    .Where(a =>
                    {
                        var range = new UtcRange(a.StartUtc, a.EndUtc);
                        return ScheduleFit.Fits(before, range) && !ScheduleFit.Fits(after, range);
                    })
                    .ToList();
            },
            () =>
            {
                db.WorkingHours.RemoveRange(db.WorkingHours.Where(w => w.BarberId == id));
                db.BreakPeriods.RemoveRange(db.BreakPeriods.Where(b => b.BarberId == id));
                db.WorkingHours.AddRange(working.Select(w => new WorkingHours
                {
                    Id = Guid.NewGuid(), BarberId = id, DayOfWeek = w.DayOfWeek, Start = w.Start, End = w.End,
                }));
                db.BreakPeriods.AddRange(breaks.Select(b => new BreakPeriod
                {
                    Id = Guid.NewGuid(), BarberId = id, DayOfWeek = b.DayOfWeek, Start = b.Start, End = b.End,
                }));
                return null;
            },
            cancelConflicts, ct);
    }

    private static void ValidateWindows(List<WindowDto> windows, string field, Dictionary<string, string[]> errors)
    {
        if (windows.Any(w => w.End <= w.Start))
        {
            errors[field] = ["Her aralığın bitişi başlangıcından sonra olmalı."];
            return;
        }

        var overlapping = windows.GroupBy(w => w.DayOfWeek).Any(day =>
        {
            var sorted = day.OrderBy(w => w.Start).ToList();
            return sorted.Zip(sorted.Skip(1)).Any(p => p.Second.Start < p.First.End);
        });
        if (overlapping)
        {
            errors[field] = ["Aynı gündeki aralıklar çakışamaz."];
        }
    }

    // ---- time off ----

    public async Task<ChangeOutcome> AddTimeOffAsync(
        StaffMember staff, Guid barberId, TimeOffRequest request, bool cancelConflicts, CancellationToken ct)
    {
        if (!staff.CanAccess(barberId))
        {
            return new ChangeOutcome.Forbidden();
        }

        var errors = new Dictionary<string, string[]>();
        if (request.EndUtc <= request.StartUtc || request.EndUtc <= runner.Now)
        {
            errors["endUtc"] = ["Bitiş, başlangıçtan sonra ve gelecekte olmalı."];
        }
        else if (request.EndUtc - request.StartUtc > TimeSpan.FromDays(MaxTimeOffDays))
        {
            errors["endUtc"] = [$"Tek seferde en fazla {MaxTimeOffDays} günlük izin girilebilir."];
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason?.Length > 200)
        {
            errors["reason"] = ["Açıklama en fazla 200 karakter olabilir."];
        }

        if (errors.Count > 0)
        {
            return new ChangeOutcome.Invalid(errors);
        }

        if (!await db.Barbers.AnyAsync(b => b.Id == barberId, ct))
        {
            return new ChangeOutcome.NotFound();
        }

        var range = new UtcRange(request.StartUtc.ToUniversalTime(), request.EndUtc.ToUniversalTime());
        return await runner.RunAsync([barberId],
            async c => (await runner.UpcomingAsync([barberId], c))
                .Where(a => range.Overlaps(new UtcRange(a.StartUtc, a.EndUtc))).ToList(),
            () =>
            {
                var timeOff = new TimeOff
                {
                    Id = Guid.NewGuid(), BarberId = barberId, StartUtc = range.Start, EndUtc = range.End, Reason = reason,
                };
                db.TimeOffs.Add(timeOff);
                return timeOff.Id;
            },
            cancelConflicts, ct);
    }

    /// <returns>False when not found, null when forbidden, true when deleted.</returns>
    public async Task<bool?> DeleteTimeOffAsync(StaffMember staff, Guid id, CancellationToken ct)
    {
        var timeOff = await db.TimeOffs.FindAsync([id], ct);
        if (timeOff is null)
        {
            return false;
        }

        if (!staff.CanAccess(timeOff.BarberId))
        {
            return null;
        }

        db.TimeOffs.Remove(timeOff);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ---- holidays ----

    public async Task<List<HolidayResponse>> ListHolidaysAsync(CancellationToken ct)
    {
        var today = (await schedules.GetShopAsync(ct)).LocalDate(runner.Now);
        return await db.ShopHolidays.AsNoTracking()
            .Where(h => h.Date >= today).OrderBy(h => h.Date)
            .Select(h => new HolidayResponse(h.Date, h.Name))
            .ToListAsync(ct);
    }

    public async Task<ChangeOutcome> SetHolidayAsync(DateOnly date, HolidayRequest request, bool cancelConflicts, CancellationToken ct)
    {
        var shop = await schedules.GetShopAsync(ct);
        var errors = new Dictionary<string, string[]>();
        if (date < shop.LocalDate(runner.Now))
        {
            errors["date"] = ["Geçmiş bir tarihe tatil girilemez."];
        }

        var name = string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim();
        if (name?.Length > 80)
        {
            errors["name"] = ["Tatil adı en fazla 80 karakter olabilir."];
        }

        if (errors.Count > 0)
        {
            return new ChangeOutcome.Invalid(errors);
        }

        // The whole shop closes, so every barber's schedule is affected.
        var barberIds = await db.Barbers.Select(b => b.Id).ToListAsync(ct);
        var day = shop.DayRange(date);
        var existing = await db.ShopHolidays.FindAsync([date], ct);
        return await runner.RunAsync(barberIds,
            async c => (await runner.UpcomingAsync(barberIds, c))
                .Where(a => a.StartUtc >= day.Start && a.StartUtc < day.End).ToList(),
            () =>
            {
                if (existing is null)
                {
                    db.ShopHolidays.Add(new ShopHoliday { Date = date, Name = name });
                }
                else
                {
                    existing.Name = name;
                }

                return null;
            },
            cancelConflicts, ct);
    }

    public async Task<bool> DeleteHolidayAsync(DateOnly date, CancellationToken ct) =>
        await db.ShopHolidays.Where(h => h.Date == date).ExecuteDeleteAsync(ct) > 0;
}
