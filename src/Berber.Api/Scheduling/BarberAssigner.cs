namespace Berber.Api.Scheduling;

public sealed record BarberLoad(Guid BarberId, int AppointmentsThatDay);

/// <summary>Picks a barber for an "any barber" booking: the least busy that day, ties broken at random.</summary>
public static class BarberAssigner
{
    public static Guid Choose(IReadOnlyList<BarberLoad> candidates, Random random)
    {
        if (candidates.Count == 0)
        {
            throw new ArgumentException("At least one candidate barber is required.", nameof(candidates));
        }

        var fewest = candidates.Min(c => c.AppointmentsThatDay);
        var leastBusy = candidates.Where(c => c.AppointmentsThatDay == fewest).ToList();
        return leastBusy[random.Next(leastBusy.Count)].BarberId;
    }
}
