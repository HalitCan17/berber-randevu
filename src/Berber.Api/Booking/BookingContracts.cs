namespace Berber.Api.Booking;

public sealed record ShopInfoResponse(string Name, string? Address, string? Phone, string TimeZoneId, int CancellationCutoffHours, int BookingHorizonDays);

public sealed record ServiceResponse(Guid Id, string Name, int DurationMinutes, decimal PriceTry);

public sealed record BarberResponse(Guid Id, string DisplayName);

/// <summary>A bookable start time and the barbers free at that time.</summary>
public sealed record SlotResponse(DateTimeOffset StartUtc, IReadOnlyList<Guid> BarberIds);

/// <param name="BarberId">Null means "any barber".</param>
public sealed record BookingRequest(
    Guid ServiceId,
    Guid? BarberId,
    DateTimeOffset StartUtc,
    string? Name,
    string? Phone,
    string? Email,
    bool KvkkConsent);

public sealed record BookingResponse(
    Guid Id,
    string ManageToken,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string BarberName,
    string ServiceName);

/// <summary>What happened to a booking attempt; the endpoint maps each case to an HTTP response.</summary>
public abstract record BookingOutcome
{
    public sealed record Created(BookingResponse Response) : BookingOutcome;
    public sealed record Invalid(Dictionary<string, string[]> Errors) : BookingOutcome;
    public sealed record SlotTaken : BookingOutcome;
    public sealed record LimitReached(int Limit) : BookingOutcome;
}
