using Berber.Api.Scheduling;

namespace Berber.UnitTests.Scheduling;

public sealed class ScheduleFitTests
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"); // UTC+3
    private static readonly DateOnly Monday = new(2030, 1, 7);

    private static DateTimeOffset Local(string hhmm) =>
        new(TimeZoneInfo.ConvertTimeToUtc(Monday.ToDateTime(TimeOnly.Parse(hhmm)), Istanbul), TimeSpan.Zero);

    private static UtcRange Appt(string from, string to) => new(Local(from), Local(to));

    private static ScheduleInput Schedule(params (string From, string To)[] work) => new()
    {
        TimeZone = Istanbul,
        WorkingHours = new Dictionary<DayOfWeek, IReadOnlyList<TimeWindow>>
        {
            [DayOfWeek.Monday] = work.Select(w => new TimeWindow(TimeOnly.Parse(w.From), TimeOnly.Parse(w.To))).ToList(),
        },
    };

    [Fact]
    public void Fits_inside_working_window_including_its_edges()
    {
        var input = Schedule(("09:00", "12:00"));

        Assert.True(ScheduleFit.Fits(input, Appt("09:00", "09:30")));
        Assert.True(ScheduleFit.Fits(input, Appt("11:30", "12:00")));
        Assert.False(ScheduleFit.Fits(input, Appt("11:45", "12:15"))); // runs past closing
        Assert.False(ScheduleFit.Fits(input, Appt("08:45", "09:15")));
    }

    [Fact]
    public void Does_not_fit_across_a_gap_between_split_shifts()
    {
        var input = Schedule(("09:00", "12:00"), ("13:00", "18:00"));

        Assert.False(ScheduleFit.Fits(input, Appt("11:45", "13:15")));
        Assert.True(ScheduleFit.Fits(input, Appt("13:00", "13:30")));
    }

    [Fact]
    public void Does_not_fit_on_day_off_break_time_off_or_holiday()
    {
        var input = Schedule(("09:00", "18:00"));
        var tuesday = new UtcRange(Local("10:00").AddDays(1), Local("10:30").AddDays(1));

        Assert.False(ScheduleFit.Fits(input, tuesday)); // no hours on Tuesday
        Assert.False(ScheduleFit.Fits(input with
        {
            Breaks = new Dictionary<DayOfWeek, IReadOnlyList<TimeWindow>>
            {
                [DayOfWeek.Monday] = [new TimeWindow(new TimeOnly(12, 0), new TimeOnly(13, 0))],
            },
        }, Appt("12:30", "13:00")));
        Assert.False(ScheduleFit.Fits(input with { TimeOffs = [Appt("10:15", "11:00")] }, Appt("10:00", "10:30")));
        Assert.False(ScheduleFit.Fits(input with { Holidays = new HashSet<DateOnly> { Monday } }, Appt("10:00", "10:30")));
    }

    [Fact]
    public void Touching_a_break_or_time_off_still_fits()
    {
        var input = Schedule(("09:00", "18:00")) with { TimeOffs = [Appt("10:30", "11:00")] };

        Assert.True(ScheduleFit.Fits(input, Appt("10:00", "10:30")));
    }
}
