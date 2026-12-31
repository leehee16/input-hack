using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class DestinationCycleTests
{
    private static Destination D(string name) => new() { Name = name };

    [Fact]
    public void NextTarget_CyclesForwardAndBackwardThroughSingleList()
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
    public void NextTarget_UnknownSelection_UsesFirstOrLastTarget()
    {
        Destination a = D("A"), b = D("B");
        IReadOnlyList<Destination> targets = [a, b];
        Assert.Same(a, DestinationCycle.NextTarget(targets, D("Unknown"), 1));
        Assert.Same(b, DestinationCycle.NextTarget(targets, D("Unknown"), -1));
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
        Assert.Same(a, DestinationCycle.NextTarget([a], D("Unknown"), 1));
    }
}
