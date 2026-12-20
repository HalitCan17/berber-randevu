using Berber.Api.Scheduling;

namespace Berber.UnitTests.Scheduling;

public sealed class BarberAssignerTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly Guid C = Guid.NewGuid();

    [Fact]
    public void Picks_the_barber_with_fewest_appointments_that_day()
    {
        var chosen = BarberAssigner.Choose([new(A, 3), new(B, 1), new(C, 2)], new Random(1));

        Assert.Equal(B, chosen);
    }

    [Fact]
    public void Ties_are_broken_among_the_least_busy_only()
    {
        var picks = Enumerable.Range(0, 200)
            .Select(seed => BarberAssigner.Choose([new(A, 1), new(B, 1), new(C, 5)], new Random(seed)))
            .ToHashSet();

        Assert.Equal(new HashSet<Guid> { A, B }, picks); // both tied barbers get picked, the busy one never
    }

    [Fact]
    public void Empty_candidate_list_throws()
    {
        Assert.Throws<ArgumentException>(() => BarberAssigner.Choose([], new Random(1)));
    }
}
