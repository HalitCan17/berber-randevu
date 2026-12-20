namespace Berber.Api.Domain;

public enum NotificationKind
{
    Confirmation,
    Rescheduled,
    CancelledByCustomer,
    CancelledByShop,
    Reminder24h,
    Reminder2h,
    BarberInvite,
}

/// <summary>
/// Outbox row: written in the same transaction as the change that caused it,
/// then delivered by a background dispatcher. Nothing is lost if sending fails.
/// </summary>
public class OutboxMessage
{
    public Guid Id { get; set; }

    /// <summary>Channel name, e.g. "email" or "sms".</summary>
    public required string Channel { get; set; }
    public required string To { get; set; }
    public string? Subject { get; set; }
    public required string Body { get; set; }
    public NotificationKind Kind { get; set; }
    public Guid? AppointmentId { get; set; }

    public DateTimeOffset DueUtc { get; set; }
    public DateTimeOffset? SentUtc { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

/// <summary>Guarantees each reminder is enqueued at most once per appointment.</summary>
public class ReminderLog
{
    public Guid AppointmentId { get; set; }
    public NotificationKind Kind { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
}

/// <summary>Single-use, expiring invite for a new barber account.</summary>
public class Invite
{
    public Guid Id { get; set; }
    public required string TokenHash { get; set; }
    public required string Email { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset? UsedUtc { get; set; }
}
