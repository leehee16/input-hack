using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class SidebarWheelLayoutTests
{
    private static Destination D(string name) => new() { Name = name };

    private static List<Destination> List(params Destination[] items) => items.ToList();

    private static string Names(IEnumerable<Destination> items) =>
        string.Join(",", items.Select(item => item.Name));

    [Fact]
    public void LookForDistance_ScaleAndOpacity()
    {
        SidebarWheelLayout.WheelLook center = SidebarWheelLayout.LookForDistance(0);
        Assert.Equal(1.00, center.Scale, 4);
        Assert.Equal(1.00, center.Opacity, 4);

        SidebarWheelLayout.WheelLook one = SidebarWheelLayout.LookForDistance(1);
        Assert.Equal(0.92, one.Scale, 4);
        Assert.Equal(0.94, one.Opacity, 4);

        SidebarWheelLayout.WheelLook two = SidebarWheelLayout.LookForDistance(2);
        Assert.Equal(0.85, two.Scale, 4);
        Assert.Equal(0.84, two.Opacity, 4);

        SidebarWheelLayout.WheelLook far = SidebarWheelLayout.LookForDistance(3);
        SidebarWheelLayout.WheelLook farther = SidebarWheelLayout.LookForDistance(9);
        Assert.Equal(0.78, far.Scale, 4);
        Assert.Equal(0.72, far.Opacity, 4);
        Assert.Equal(far, farther);

        // 음수 거리는 중심으로 본다.
        Assert.Equal(center, SidebarWheelLayout.LookForDistance(-1));
    }

    [Fact]
    public void Arrange_NoActive_KeepsBaseOrderAndGroups()
    {
        Destination a = D("A"), b = D("B"), x = D("X"), y = D("Y");
        var result = SidebarWheelLayout.Arrange(List(a, b), List(x, y), null);
        Assert.Equal("A,B,X,Y", Names(result));
    }

    [Fact]
    public void Arrange_ActiveNotInLists_KeepsBaseOrder()
    {
        Destination a = D("A"), b = D("B"), x = D("X"), other = D("other");
        var result = SidebarWheelLayout.Arrange(List(a, b), List(x), other, new HashSet<Destination> { a });
        Assert.Equal("A,B,X", Names(result));
    }

    [Fact]
    public void Arrange_ActiveMiddle_StaysCenteredInBaseOrder()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e), List(), c);
        Assert.Equal("A,B,C,D,E", Names(result));
    }

    [Fact]
    public void Arrange_ActiveFirst_CentersActiveWithItemsBothSides()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e), List(), a);
        Assert.Equal("B,C,A,D,E", Names(result));
    }

    [Fact]
    public void Arrange_ActiveLast_CentersActive()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e), List(), e);
        Assert.Equal("A,B,E,C,D", Names(result));
    }

    [Fact]
    public void Arrange_Attention_PulledToAdjacentSlotBeforeTop()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e), List(), c,
            new HashSet<Destination> { e });
        Assert.Equal("A,B,C,E,D", Names(result));
        Assert.Equal("E", result[3].Name); // 현재 탭 +1칸
    }

    [Fact]
    public void Arrange_TwoAttention_GoBelowThenAbove()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e), List(), c,
            new HashSet<Destination> { d, e });
        // 기본 순서에서 D가 E보다 앞이므로 D는 +1(아래), E는 -1(위)
        Assert.Equal("A,E,C,D,B", Names(result));
    }

    [Fact]
    public void Arrange_ThreeAttention_DistancesOneThenTwo()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E"), f = D("F"), g = D("G");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e, f, g), List(), d,
            new HashSet<Destination> { e, f, g });
        Assert.Equal("A,B,F,D,E,G,C", Names(result));
        int center = result.IndexOf(d);
        Assert.Equal(1, Math.Abs(result.IndexOf(e) - center));
        Assert.Equal(1, Math.Abs(result.IndexOf(f) - center));
        Assert.Equal(2, Math.Abs(result.IndexOf(g) - center));
    }

    [Fact]
    public void Arrange_AttentionInOtherGroup_DoesNotCrossGroupBoundary()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), x = D("X"), y = D("Y");
        var result = SidebarWheelLayout.Arrange(List(a, b, c), List(x, y), b,
            new HashSet<Destination> { y });
        Assert.Equal("A,B,C,X,Y", Names(result));
        // Tab 전환 그룹이 항상 먼저 온다.
        Assert.True(ReferenceEquals(result[0], a));
        Assert.True(ReferenceEquals(result[1], b));
        Assert.True(ReferenceEquals(result[2], c));
    }

    [Fact]
    public void Arrange_ActiveInExcludedGroup_CentersExcludedAndKeepsTabBase()
    {
        Destination a = D("A"), b = D("B"), x = D("X"), y = D("Y"), z = D("Z");
        var result = SidebarWheelLayout.Arrange(List(a, b), List(x, y, z), x);
        Assert.Equal("A,B,Y,X,Z", Names(result));
    }

    [Fact]
    public void Arrange_SingleAndEmpty()
    {
        Destination a = D("A");
        Assert.Equal("A", Names(SidebarWheelLayout.Arrange(List(a), List(), a)));
        Assert.Equal("", Names(SidebarWheelLayout.Arrange(List(), List(), null)));
    }

    [Fact]
    public void Arrange_TwoItems_ActiveFirst()
    {
        Destination a = D("A"), b = D("B");
        var result = SidebarWheelLayout.Arrange(List(a, b), List(), a);
        Assert.Equal("B,A", Names(result));
    }
}
