using Berber.Api.Scheduling;

namespace Berber.UnitTests.Scheduling;

public sealed class SlotCalculatorTests
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"); // UTC+3, no DST

    // Monday 7 January 2030. "Now" is the day before, so lead time and horizon do not interfere.
    private static readonly DateOnly Monday = new(2030, 1, 7);
    private static readonly DateTimeOffset SundayNoonUtc = new(2030, 1, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Returns_15min_steps_within_working_hours()
    {
        var input = Schedule(work: ("09:00", "12:00"));

        var slots = SlotCalculator.GetSlots(input, Monday, durationMinutes: 30, SundayNoonUtc);

        Assert.Equal(Local("09:00"), slots[0]);
        Assert.Equal(Local("11:30"), slots[^1]);
        Assert.Equal(11, slots.Count); // 09:00, 09:15, ... 11:30
        Assert.All(slots.Zip(slots.Skip(1)), p => Assert.Equal(TimeSpan.FromMinutes(15), p.Second - p.First));
    }

    [Fact]
    public void Excludes_slots_overlapping_existing_appointment()
    {
        var input = Schedule(work: ("09:00", "11:00")) with
        {
            Busy = [new UtcRange(Local("10:00"), Local("10:30"))],
        };

        var slots = SlotCalculator.GetSlots(input, Monday, durationMinutes: 30, SundayNoonUtc);

        // 09:45 would run into 10:00, 10:00 and 10:15 overlap; 09:30 ends exactly at 10:00 and 10:30 starts at its end.
        Assert.Equal(Times("09:00", "09:15", "09:30", "10:30"), slots);
    }

    [Fact]
    public void Excludes_break_and_time_off()
    {
        var input = Schedule(work: ("09:00", "14:00")) with
        {
            Breaks = Weekly(DayOfWeek.Monday, ("12:00", "13:00")),
            TimeOffs = [new UtcRange(Local("09:00"), Local("11:00"))],
        };

        var slots = SlotCalculator.GetSlots(input, Monday, durationMinutes: 60, SundayNoonUtc);

        Assert.Equal(Times("11:00", "13:00"), slots);
    }

    [Fact]
    public void Holiday_returns_empty()
    {
        var input = Schedule(work: ("09:00", "18:00")) with { Holidays = new HashSet<DateOnly> { Monday } };

        Assert.Empty(SlotCalculator.GetSlots(input, Monday, durationMinutes: 30, SundayNoonUtc));
    }

    [Fact]
    public void Day_without_working_hours_returns_empty()
    {
        var input = Schedule(work: ("09:00", "18:00")); // Monday only

        Assert.Empty(SlotCalculator.GetSlots(input, Monday.AddDays(1), durationMinutes: 30, SundayNoonUtc));
    }

    [Fact]
    public void Service_must_fit_before_end_of_day()
    {
        var input = Schedule(work: ("09:00", "19:00"));

        var slots = SlotCalculator.GetSlots(input, Monday, durationMinutes: 60, SundayNoonUtc);

        Assert.Equal(Local("18:00"), slots[^1]);
        Assert.DoesNotContain(Local("18:15"), slots);
    }

    [Fact]
    public void Supports_split_shifts()
    {
        var input = Schedule(work: [("09:00", "10:00"), ("15:00", "16:00")]);

        var slots = SlotCalculator.GetSlots(input, Monday, durationMinutes: 60, SundayNoonUtc);

        Assert.Equal(Times("09:00", "15:00"), slots);
    }

    [Fact]
    public void Excludes_past_and_within_min_lead_time()
    {
        var input = Schedule(work: ("09:00", "12:00")) with { MinLeadMinutes = 30 };
        var now = Local("10:05"); // Monday 10:05 Istanbul

        var slots = SlotCalculator.GetSlots(input, Monday, durationMinutes: 30, now);

        // Earliest allowed start is 10:35, so the first slot on the 15-minute grid is 10:45.
        Assert.Equal(Local("10:45"), slots[0]);
    }

    [Fact]
    public void Past_day_returns_empty()
    {
        var input = Schedule(work: ("09:00", "18:00"));
        var tuesdayUtc = new DateTimeOffset(2030, 1, 8, 6, 0, 0, TimeSpan.Zero);

        Assert.Empty(SlotCalculator.GetSlots(input, Monday, durationMinutes: 30, tuesdayUtc));
    }

    [Fact]
    public void Beyond_horizon_returns_empty()
    {
        var input = Schedule(work: ("09:00", "18:00")) with { BookingHorizonDays = 30 };

        var day30 = SlotCalculator.GetSlots(input, new DateOnly(2030, 2, 4), 30, SundayNoonUtc); // Monday, 29 days later
        var day36 = SlotCalculator.GetSlots(input, new DateOnly(2030, 2, 11), 30, SundayNoonUtc); // Monday, 36 days later

        Assert.NotEmpty(day30);
        Assert.Empty(day36);
    }

    [Fact]
    public void Uses_shop_timezone()
    {
        // 01:00-02:00 on Monday in Istanbul is 22:00-23:00 on Sunday in UTC.
        var input = Schedule(work: ("01:00", "02:00"));
        var saturdayUtc = new DateTimeOffset(2030, 1, 5, 12, 0, 0, TimeSpan.Zero);

        var slots = SlotCalculator.GetSlots(input, Monday, durationMinutes: 30, saturdayUtc);

        Assert.Equal(new DateTimeOffset(2030, 1, 6, 22, 0, 0, TimeSpan.Zero), slots[0]);
        Assert.Equal(TimeSpan.Zero, slots[0].Offset);
        Assert.Equal(3, slots.Count); // 01:00, 01:15, 01:30
    }

    [Fact]
    public void Rejects_non_positive_duration()
    {
        var input = Schedule(work: ("09:00", "12:00"));

        Assert.Throws<ArgumentOutOfRangeException>(() => SlotCalculator.GetSlots(input, Monday, 0, SundayNoonUtc));
    }

    // ---- helpers ----

    private static ScheduleInput Schedule((string Start, string End) work) => Schedule(work: [work]);

    private static ScheduleInput Schedule((string Start, string End)[] work) => new()
    {
        TimeZone = Istanbul,
        WorkingHours = Weekly(DayOfWeek.Monday, work),
        MinLeadMinutes = 0,
    };

    private static IReadOnlyDictionary<DayOfWeek, IReadOnlyList<TimeWindow>> Weekly(
        DayOfWeek day, params (string Start, string End)[] windows) =>
        new Dictionary<DayOfWeek, IReadOnlyList<TimeWindow>>
        {
            [day] = windows.Select(w => new TimeWindow(TimeOnly.Parse(w.Start), TimeOnly.Parse(w.End))).ToList(),
        };

    /// <summary>A Monday wall-clock time in Istanbul, as a UTC instant.</summary>
    private static DateTimeOffset Local(string hhmm)
    {
        var local = Monday.ToDateTime(TimeOnly.Parse(hhmm));
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, Istanbul), TimeSpan.Zero);
    }

    private static List<DateTimeOffset> Times(params string[] hhmm) => hhmm.Select(Local).ToList();
}
