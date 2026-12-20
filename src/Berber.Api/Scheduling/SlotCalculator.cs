namespace Berber.Api.Scheduling;

/// <summary>
/// Computes the bookable start times for one barber on one day.
/// Pure function: same input, same output, no I/O, no clock — "now" is passed in.
/// </summary>
public static class SlotCalculator
{
    /// <returns>Bookable start instants in UTC, ascending.</returns>
    public static IReadOnlyList<DateTimeOffset> GetSlots(
        ScheduleInput input, DateOnly date, int durationMinutes, DateTimeOffset nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationMinutes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(input.SlotStepMinutes);

        var todayLocal = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, input.TimeZone).DateTime);
        if (date < todayLocal || date > todayLocal.AddDays(input.BookingHorizonDays) || input.Holidays.Contains(date))
        {
            return [];
        }

        var windows = input.WorkingHours.GetValueOrDefault(date.DayOfWeek) ?? [];
        if (windows.Count == 0)
        {
            return [];
        }

        // Everything that blocks a slot on this day, as absolute UTC ranges.
        var blocked = input.Busy
            .Concat(input.TimeOffs)
            .Concat((input.Breaks.GetValueOrDefault(date.DayOfWeek) ?? [])
                .Select(b => ToUtcRange(date, b, input.TimeZone))
                .OfType<UtcRange>())
            .ToList();

        var earliestStart = nowUtc.ToUniversalTime().AddMinutes(input.MinLeadMinutes);
        var duration = TimeSpan.FromMinutes(durationMinutes);
        var step = TimeSpan.FromMinutes(input.SlotStepMinutes);
        var slots = new SortedSet<DateTimeOffset>();

        foreach (var window in windows)
        {
            // Walk the window on a fixed grid that starts at the window's own start (09:00, 09:15, ...).
            for (var start = window.Start.ToTimeSpan(); start + duration <= window.End.ToTimeSpan(); start += step)
            {
                var startUtc = ToUtc(date, TimeOnly.FromTimeSpan(start), input.TimeZone);
                if (startUtc is null || startUtc < earliestStart)
                {
                    continue;
                }

                var candidate = new UtcRange(startUtc.Value, startUtc.Value + duration);
                if (!blocked.Any(candidate.Overlaps))
                {
                    slots.Add(candidate.Start);
                }
            }
        }

        return slots.ToList();
    }

    private static UtcRange? ToUtcRange(DateOnly date, TimeWindow window, TimeZoneInfo zone)
    {
        var start = ToUtc(date, window.Start, zone);
        var end = ToUtc(date, window.End, zone);
        return start is null || end is null ? null : new UtcRange(start.Value, end.Value);
    }

    /// <summary>Local wall-clock time to a UTC instant. Null for times skipped by a DST jump.</summary>
    private static DateTimeOffset? ToUtc(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            return null;
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }
}
