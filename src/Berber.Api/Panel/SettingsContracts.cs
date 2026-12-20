namespace Berber.Api.Panel;

// ---- services ----

public sealed record ServiceRequest(string? Name, int DurationMinutes, decimal PriceTry, bool IsActive = true);

public sealed record ServiceAdminResponse(Guid Id, string Name, int DurationMinutes, decimal PriceTry, bool IsActive);

// ---- shop ----

public sealed record ShopSettingsDto(
    string? Name,
    string? Address,
    string? Phone,
    string? TimeZoneId,
    int CancellationCutoffHours,
    int BookingHorizonDays,
    int MinLeadMinutes,
    int RetentionMonths);

// ---- barbers ----

public sealed record BarberUpdateRequest(string? DisplayName, bool IsActive, List<Guid>? ServiceIds);

/// <summary>A weekly window in the shop's local time, e.g. Monday 09:00-13:00.</summary>
public sealed record WindowDto(DayOfWeek DayOfWeek, TimeOnly Start, TimeOnly End);

public sealed record ScheduleRequest(List<WindowDto>? WorkingHours, List<WindowDto>? Breaks);

public sealed record TimeOffRequest(DateTimeOffset StartUtc, DateTimeOffset EndUtc, string? Reason);

public sealed record TimeOffResponse(Guid Id, DateTimeOffset StartUtc, DateTimeOffset EndUtc, string? Reason);

public sealed record BarberDetailResponse(
    Guid Id,
    string DisplayName,
    bool IsActive,
    bool HasAccount,
    List<Guid> ServiceIds,
    List<WindowDto> WorkingHours,
    List<WindowDto> Breaks,
    List<TimeOffResponse> TimeOffs);

// ---- holidays ----

public sealed record HolidayRequest(string? Name);

public sealed record HolidayResponse(DateOnly Date, string? Name);

// ---- schedule changes that may strand bookings ----

/// <summary>Result of an applied change: the new item's id (if any) and the bookings it cancelled.</summary>
public sealed record ChangeResponse(Guid? Id, List<Guid> CancelledAppointmentIds);

public abstract record ChangeOutcome
{
    public sealed record Applied(Guid? Id, List<Guid> CancelledAppointmentIds) : ChangeOutcome;
    public sealed record Conflicts(List<PanelAppointmentResponse> Appointments) : ChangeOutcome;
    public sealed record Invalid(Dictionary<string, string[]> Errors) : ChangeOutcome;
    public sealed record NotFound : ChangeOutcome;
    public sealed record Forbidden : ChangeOutcome;
}

// ---- statistics ----

public sealed record TopServiceStat(Guid ServiceId, string Name, int Count);

public sealed record BarberStat(Guid BarberId, string Name, int Total, int Completed, int NoShow);

public sealed record StatsResponse(
    int Total,
    int Completed,
    int NoShow,
    int CancelledByCustomer,
    int CancelledByShop,
    int Upcoming,
    double NoShowRate, // no-shows among appointments that were due to happen (completed + no-show)
    decimal RevenueTry, // completed appointments valued at the services' current prices
    List<TopServiceStat> TopServices,
    List<BarberStat> PerBarber);

// ---- KVKK ----

public sealed record AnonymizeRequest(string? Phone);

public sealed record AnonymizeResponse(int AnonymizedAppointments, int CancelledAppointments);
