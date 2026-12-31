using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class DestinationCycleTests
{
    private static Destination D(string name, bool inTabGroup = true) => new()
    {
        Name = name,
        InTabGroup = inTabGroup,
    };

    [Fact]
    public void TabGroupTargets_ExcludesExcludedGroupRows()
    {
        Destination a = D("A"), b = D("B"), google = D("Google", inTabGroup: false), c = D("C");
        Assert.Equal([a, b, c], DestinationCycle.TabGroupTargets([a, google, b, c]));
    }

    [Fact]
    public void NextTarget_CyclesForwardAndBackwardWithinTabGroupTargets()
    {
        Destination a = D("A"), b = D("B"), c = D("C");
        IReadOnlyList<Destination> targets = [a, b, c];
        Assert.Same(b, DestinationCycle.NextTarget(targets, a, 1));
        Assert.Same(c, DestinationCycle.NextTarget(targets, b, 1));
        Assert.Same(a, DestinationCycle.NextTarget(targets, c, 1));
        Assert.Same(c, DestinationCycle.NextTarget(targets, a, -1));
        Assert.Same(b, DestinationCycle.NextTarget(targets, c, -1));
    }

    [Fact]
    public void NextTarget_FromExcludedOrUnknownSelection_UsesFirstOrLastTarget()
    {
        Destination a = D("A"), b = D("B"), google = D("Google", inTabGroup: false);
        IReadOnlyList<Destination> targets = [a, b];
        Assert.Same(a, DestinationCycle.NextTarget(targets, google, 1));
        Assert.Same(b, DestinationCycle.NextTarget(targets, google, -1));
        Assert.Same(a, DestinationCycle.NextTarget(targets, null, 1));
        Assert.Same(b, DestinationCycle.NextTarget(targets, null, -1));
    }

    [Fact]
    public void NextTarget_NoTargets_ReturnsNull()
    {
        Assert.Null(DestinationCycle.NextTarget([], D("A"), 1));
        Assert.Null(DestinationCycle.NextTarget([], null, -1));
    }

    [Fact]
    public void NextTarget_SingleTarget_ReturnsThatTarget()
    {
        Destination a = D("A");
        Assert.Same(a, DestinationCycle.NextTarget([a], a, 1));
        Assert.Same(a, DestinationCycle.NextTarget([a], a, -1));
        Assert.Same(a, DestinationCycle.NextTarget([a], D("Google", inTabGroup: false), 1));
    }
}
