using Berber.Api.Domain;

namespace Berber.Api.Panel;

public sealed record PanelAppointmentResponse(
    Guid Id,
    Guid BarberId,
    string BarberName,
    Guid ServiceId,
    string ServiceName,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    AppointmentStatus Status,
    string CustomerName,
    string CustomerPhone,
    string? CustomerEmail,
    bool WasAnyBarber);

public sealed record PanelBarberResponse(Guid Id, string DisplayName, bool IsActive);

public sealed record StatusChangeRequest(AppointmentStatus? Status);

/// <summary>A booking the staff enter themselves (phone call, walk-in). Email is optional.</summary>
public sealed record ManualBookingRequest(
    Guid ServiceId, Guid BarberId, DateTimeOffset StartUtc, string? Name, string? Phone, string? Email);

public abstract record PanelOutcome
{
    public sealed record Ok(PanelAppointmentResponse Appointment) : PanelOutcome;
    public sealed record NotFound : PanelOutcome;
    public sealed record Forbidden : PanelOutcome;
    public sealed record Invalid(Dictionary<string, string[]> Errors) : PanelOutcome;
    public sealed record Conflict(string Code, string Title) : PanelOutcome;
}
