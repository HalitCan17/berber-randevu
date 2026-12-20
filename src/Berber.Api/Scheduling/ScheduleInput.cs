namespace Berber.Api.Scheduling;

/// <summary>A wall-clock window within one day, in the shop's time zone.</summary>
public sealed record TimeWindow(TimeOnly Start, TimeOnly End);

/// <summary>An absolute, half-open time range [Start, End).</summary>
public sealed record UtcRange(DateTimeOffset Start, DateTimeOffset End)
{
    /// <summary>Half-open overlap: ranges that only touch (one ends when the other starts) do not overlap.</summary>
    public bool Overlaps(UtcRange other) => Start < other.End && other.Start < End;
}

/// <summary>
/// Everything the slot calculator needs to know about one barber's schedule.
/// Plain data, no database: callers load it, the calculator stays pure and easy to test.
/// </summary>
public sealed record ScheduleInput
{
    public required TimeZoneInfo TimeZone { get; init; }

    /// <summary>Weekly working windows per weekday. A day may have several (split shift) or none (day off).</summary>
    public required IReadOnlyDictionary<DayOfWeek, IReadOnlyList<TimeWindow>> WorkingHours { get; init; }

    /// <summary>Weekly recurring breaks per weekday, e.g. lunch.</summary>
    public IReadOnlyDictionary<DayOfWeek, IReadOnlyList<TimeWindow>> Breaks { get; init; } =
        new Dictionary<DayOfWeek, IReadOnlyList<TimeWindow>>();

    /// <summary>One-off absences of the barber.</summary>
    public IReadOnlyList<UtcRange> TimeOffs { get; init; } = [];

    /// <summary>Days the whole shop is closed, as local dates.</summary>
    public IReadOnlySet<DateOnly> Holidays { get; init; } = new HashSet<DateOnly>();

    /// <summary>Existing Booked appointments of the barber.</summary>
    public IReadOnlyList<UtcRange> Busy { get; init; } = [];

    public int SlotStepMinutes { get; init; } = 15;
    public int MinLeadMinutes { get; init; } = 30;
    public int BookingHorizonDays { get; init; } = 30;
}
