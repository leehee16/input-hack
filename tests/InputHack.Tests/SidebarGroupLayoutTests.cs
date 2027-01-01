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
        Assert.Equal(2, SidebarGroupLayout.SeparatorIndex(initial));
        Assert.Equal(2, SidebarGroupLayout.SeparatorIndex(reordered));
    }

    [Fact]
    public void Order_KeepsSeparateDestinationsWithMatchingNames()
    {
        Destination first = new() { Name = "Same" };
        Destination second = new() { Name = "Same" };

        Assert.Equal([first, second], SidebarGroupLayout.Order([first, second]));
    }

    [Fact]
    public void SeparatorIndex_OnlyWhenBothGroupsExist()
    {
        Destination included = new() { Name = "Included" };
        Destination excluded = new() { Name = "Excluded", InCycle = false };

        Assert.Equal(1, SidebarGroupLayout.SeparatorIndex([included, excluded]));
        Assert.Equal(-1, SidebarGroupLayout.SeparatorIndex([included]));
        Assert.Equal(-1, SidebarGroupLayout.SeparatorIndex([excluded]));
        Assert.Equal(-1, SidebarGroupLayout.SeparatorIndex([]));
    }
}
