namespace Berber.Api.Domain;

public enum AppointmentStatus
{
    Booked,
    Completed,
    NoShow,
    CancelledByCustomer,
    CancelledByShop,
}

public class Appointment
{
    public Guid Id { get; set; }
    public Guid BarberId { get; set; }
    public Barber? Barber { get; set; }
    public Guid ServiceId { get; set; }
    public Service? Service { get; set; }

    /// <summary>Start and end in UTC. The range is half-open: [StartUtc, EndUtc).</summary>
    public DateTimeOffset StartUtc { get; set; }
    public DateTimeOffset EndUtc { get; set; }

    /// <summary>Only <see cref="AppointmentStatus.Booked"/> appointments block a slot.</summary>
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Booked;

    public required string CustomerName { get; set; }

    /// <summary>Normalized E.164 form, e.g. "+905321234567".</summary>
    public required string CustomerPhone { get; set; }
    public required string CustomerEmail { get; set; }

    /// <summary>SHA-256 hash (hex) of the secret manage-link token. The token itself is never stored.</summary>
    public required string ManageTokenHash { get; set; }

    /// <summary>The customer chose "any barber"; a reschedule may reassign.</summary>
    public bool WasAnyBarber { get; set; }

    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Set when the customer's personal data was wiped (retention or deletion request).</summary>
    public DateTimeOffset? AnonymizedUtc { get; set; }
}
