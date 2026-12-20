namespace Berber.Api.Scheduling;

/// <summary>
/// Does an existing appointment still fit a barber's schedule? Used to find the bookings a schedule
/// change would strand. Pure: same inputs as the slot calculator, no database.
/// </summary>
public static class ScheduleFit
{
    public static bool Fits(ScheduleInput schedule, UtcRange appointment)
    {
        var start = TimeZoneInfo.ConvertTime(appointment.Start, schedule.TimeZone);
        var end = TimeZoneInfo.ConvertTime(appointment.End, schedule.TimeZone);
        var date = DateOnly.FromDateTime(start.DateTime);

        if (schedule.Holidays.Contains(date) || DateOnly.FromDateTime(end.DateTime) != date)
        {
            return false; // shop closed, or the appointment runs past midnight
        }

        var from = TimeOnly.FromDateTime(start.DateTime);
        var to = TimeOnly.FromDateTime(end.DateTime);

        var insideWorkingHours = schedule.WorkingHours.TryGetValue(start.DayOfWeek, out var windows)
            && windows.Any(w => w.Start <= from && to <= w.End);
        if (!insideWorkingHours)
        {
            return false;
        }

        if (schedule.Breaks.TryGetValue(start.DayOfWeek, out var breaks) && breaks.Any(b => b.Start < to && from < b.End))
        {
            return false;
        }

        return !schedule.TimeOffs.Any(t => t.Overlaps(appointment));
    }
}
