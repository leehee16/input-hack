using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class SidebarGroupLayoutTests
{
    [Fact]
    public void Order_PreservesManualOrderWithinBothGroups()
    {
        Destination first = new() { Name = "First" };
        Destination second = new() { Name = "Second" };
        Destination excludedFirst = new() { Name = "Excluded first", InCycle = false };
        Destination excludedSecond = new() { Name = "Excluded second", InCycle = false };

        List<Destination> initial = SidebarGroupLayout.Order([excludedFirst, first, excludedSecond, second]);
        List<Destination> reordered = SidebarGroupLayout.Order([excludedSecond, second, first, excludedFirst]);

        Assert.Equal([first, second, excludedFirst, excludedSecond], initial);
        Assert.Equal([second, first, excludedSecond, excludedFirst], reordered);
    }

    [Fact]
    public void Order_KeepsSeparateDestinationsWithMatchingNames()
    {
        Destination first = new() { Name = "Same" };
        Destination second = new() { Name = "Same" };

        Assert.Equal([first, second], SidebarGroupLayout.Order([first, second]));
    }

    [Fact]
    public void Order_PlacesBottomGroupBelowTheLegacyExcludedGroup()
    {
        Destination included = new() { Name = "Included" };
        Destination excluded = new() { Name = "Excluded", InCycle = false };
        Destination bottom = new() { Name = "Bottom", InCycle = false, InBottomGroup = true };

        Assert.Equal([included, excluded, bottom], SidebarGroupLayout.Order([bottom, excluded, included]));
    }

    [Fact]
    public void Move_BetweenGroupsUsesTargetSideAndUpdatesShortcutMembership()
    {
        var moving = new Destination { Name = "Moving" };
        var upper = new Destination { Name = "Upper" };
        var lower = new Destination { Name = "Lower", InCycle = false };
        var items = new List<Destination> { moving, upper, lower };

        Assert.True(SidebarGroupLayout.Move(items, moving, SidebarGroup.Middle, lower, after: true));
        Assert.False(moving.InCycle);
        Assert.Equal([upper, lower, moving], SidebarGroupLayout.Order(items));

        Assert.True(SidebarGroupLayout.Move(items, moving, SidebarGroup.Top, upper, after: false));
        Assert.True(moving.InCycle);
        Assert.Equal([moving, upper, lower], SidebarGroupLayout.Order(items));
    }

    [Fact]
    public void Move_ToEmptyGroupUpdatesMembershipEvenWhenUnderlyingIndexStaysTheSame()
    {
        var only = new Destination();
        var items = new List<Destination> { only };

        Assert.True(SidebarGroupLayout.Move(items, only, SidebarGroup.Bottom, anchor: null, after: true));
        Assert.False(only.InCycle);
        Assert.True(only.InBottomGroup);
        Assert.Single(items);

        Assert.True(SidebarGroupLayout.Move(items, only, SidebarGroup.Top, anchor: null, after: true));
        Assert.True(only.InCycle);
        Assert.False(only.InBottomGroup);
        Assert.Single(items);
    }

    [Fact]
    public void Move_WithinGroupReordersWithoutChangingMembership()
    {
        var first = new Destination { InCycle = false };
        var second = new Destination { InCycle = false };
        var items = new List<Destination> { first, second };

        Assert.True(SidebarGroupLayout.Move(items, first, SidebarGroup.Middle, second, after: true));
        Assert.Equal([second, first], items);
        Assert.All(items, item => Assert.False(item.InCycle));
        Assert.False(SidebarGroupLayout.Move(items, first, SidebarGroup.Middle, second, after: true));
    }
}
