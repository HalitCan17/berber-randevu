using Berber.Api.Domain;

namespace Berber.Api.Manage;

public sealed record ManageDetailsResponse(
    Guid Id,
    AppointmentStatus Status,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    Guid ServiceId,
    string ServiceName,
    Guid BarberId,
    string BarberName,
    bool WasAnyBarber,
    string CustomerName,
    bool CanChange, // true while the customer may still cancel or reschedule by link
    int CancellationCutoffHours,
    string? ShopPhone);

public sealed record RescheduleRequest(DateTimeOffset StartUtc);

public sealed record ManageSlotResponse(DateTimeOffset StartUtc);

public abstract record ManageOutcome
{
    public sealed record Ok(ManageDetailsResponse Details) : ManageOutcome;
    public sealed record NotFound : ManageOutcome;
    public sealed record NotActive : ManageOutcome;
    public sealed record CutoffPassed(int CutoffHours, string? ShopPhone) : ManageOutcome;
    public sealed record SlotTaken : ManageOutcome;
}
