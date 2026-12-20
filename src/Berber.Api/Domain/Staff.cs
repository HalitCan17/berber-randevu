namespace Berber.Api.Domain;

public class Barber
{
    public Guid Id { get; set; }
    public required string DisplayName { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Identity user that logs in as this barber; null until an invite is accepted.</summary>
    public string? UserId { get; set; }

    public List<BarberService> Services { get; set; } = [];
    public List<WorkingHours> WorkingHours { get; set; } = [];
    public List<BreakPeriod> Breaks { get; set; } = [];
    public List<TimeOff> TimeOffs { get; set; } = [];
}

public class Service
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public int DurationMinutes { get; set; }
    public decimal PriceTry { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Which barber offers which service.</summary>
public class BarberService
{
    public Guid BarberId { get; set; }
    public Guid ServiceId { get; set; }
    public Service? Service { get; set; }
}

/// <summary>A weekly working window, in the shop's local time. A barber may have several per day.</summary>
public class WorkingHours
{
    public Guid Id { get; set; }
    public Guid BarberId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
}

/// <summary>A weekly recurring break (e.g. lunch), in the shop's local time.</summary>
public class BreakPeriod
{
    public Guid Id { get; set; }
    public Guid BarberId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
}

/// <summary>A one-off absence (leave, sick day) as an absolute UTC range.</summary>
public class TimeOff
{
    public Guid Id { get; set; }
    public Guid BarberId { get; set; }
    public DateTimeOffset StartUtc { get; set; }
    public DateTimeOffset EndUtc { get; set; }
    public string? Reason { get; set; }
}
