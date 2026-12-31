using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class SidebarWheelLayoutTests
{
    private static Destination D(string name, bool inTabGroup = true) => new()
    {
        Name = name,
        InTabGroup = inTabGroup,
    };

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
    public void AnchorFraction_IsBelowCenter()
    {
        Assert.Equal(0.72, SidebarWheelLayout.AnchorFraction, 4);
        Assert.True(SidebarWheelLayout.AnchorFraction > 0.5);
        Assert.True(SidebarWheelLayout.AnchorFraction < 1.0);
        Assert.Equal(720, SidebarWheelLayout.AnchorY(1000), 4);
        Assert.Equal(0, SidebarWheelLayout.AnchorY(0), 4);
    }

    [Fact]
    public void ComputeAnchorPads_PlacesFocusAtSeventyTwoPercent()
    {
        // 뷰포트 1000, 중심 항목 높이 60, 위·아래 콘텐츠 없음.
        (double topPad, double bottomPad) = SidebarWheelLayout.ComputeAnchorPads(1000, 0, 60, 0);
        Assert.Equal(690, topPad, 4);
        Assert.Equal(250, bottomPad, 4);
        // 중심이 기준점(720)에 온다.
        Assert.Equal(SidebarWheelLayout.AnchorY(1000), topPad + 30, 4);
        // 위·아래 여백과 항목 높이를 합치면 뷰포트를 채운다.
        Assert.Equal(1000, topPad + 60 + bottomPad, 4);
    }

    [Fact]
    public void ComputeAnchorPads_AccountsForExistingContentAboveAndBelow()
    {
        (double topPad, double bottomPad) = SidebarWheelLayout.ComputeAnchorPads(1000, 200, 60, 400);
        Assert.Equal(490, topPad, 4); // 720 - 30 - 200
        Assert.Equal(0, bottomPad, 4); // 280 - 30 - 400 < 0
        Assert.Equal(720, 200 + topPad + 30, 4);

        // 위 콘텐츠가 이미 기준점보다 크면 위 여백은 0.
        (double bigAboveTop, _) = SidebarWheelLayout.ComputeAnchorPads(1000, 900, 60, 0);
        Assert.Equal(0, bigAboveTop, 4);

        // 뷰포트가 아직 없으면 여백 없음.
        Assert.Equal((0, 0), SidebarWheelLayout.ComputeAnchorPads(0, 100, 60, 100));
    }

    [Fact]
    public void ComputeScrollOffset_AnchorsFocusAtSeventyTwoPercent()
    {
        // topPad 490 + 콘텐츠 위 200 = 690, 높이 60 → 690+30-720 = 0.
        Assert.Equal(0, SidebarWheelLayout.ComputeScrollOffset(1000, 690, 60, 500), 4);
        // topPad 490 + 콘텐츠 위 230 = 720 → 720+30-720 = 30.
        Assert.Equal(30, SidebarWheelLayout.ComputeScrollOffset(1000, 720, 60, 500), 4);
        // 스크롤 범위를 넘으면 maxOffset으로 제한.
        Assert.Equal(20, SidebarWheelLayout.ComputeScrollOffset(1000, 720, 60, 20), 4);
        // 음수는 0으로 제한.
        Assert.Equal(0, SidebarWheelLayout.ComputeScrollOffset(1000, 100, 60, 500), 4);
        Assert.Equal(0, SidebarWheelLayout.ComputeScrollOffset(0, 100, 60, 500), 4);
    }

    [Theory]
    [InlineData(120, 600, 32, 18)]
    [InlineData(500, 160, 40, 200)]
    [InlineData(1000, 0, 60, 0)]
    public void AnchorPadsAndOffset_AlignFocusAcrossContentAndViewportSizes(
        double viewportHeight, double above, double rowHeight, double below)
    {
        (double top, double bottom) = SidebarWheelLayout.ComputeAnchorPads(viewportHeight, above, rowHeight, below);
        double maxOffset = top + above + rowHeight + below + bottom - viewportHeight;
        double offset = SidebarWheelLayout.ComputeScrollOffset(viewportHeight, top + above, rowHeight, maxOffset);
        Assert.Equal(SidebarWheelLayout.AnchorY(viewportHeight), top + above + rowHeight / 2 - offset, 4);
    }

    [Fact]
    public void ResolveFocusIndex_UsesVisibleActiveRowInEitherGroup()
    {
        Destination a = D("A"), b = D("B"), x = D("X", inTabGroup: false);
        Assert.Equal(0, SidebarWheelLayout.ResolveFocusIndex([a, b, x], a));
        Assert.Equal(2, SidebarWheelLayout.ResolveFocusIndex([a, b, x], x));
    }

    [Fact]
    public void ResolveFocusIndex_FirstLoadUsesLastTabThenLastVisibleRow()
    {
        Destination a = D("A"), b = D("B");
        Destination x = D("X", inTabGroup: false), y = D("Y", inTabGroup: false);
        Assert.Equal(1, SidebarWheelLayout.ResolveFocusIndex([a, b, x, y], null));
        Assert.Equal(1, SidebarWheelLayout.ResolveFocusIndex([x, y], null));
        Assert.Equal(-1, SidebarWheelLayout.ResolveFocusIndex([], null));
        Assert.Equal(1, SidebarWheelLayout.ResolveFocusIndex([a, b], x));
    }

    [Fact]
    public void Arrange_FirstLoadRetainsBaseOrderInBothGroups()
    {
        Destination a = D("A"), b = D("B"), x = D("X"), y = D("Y");
        Assert.Equal([a, b, x, y], SidebarWheelLayout.Arrange([a, b], [x, y], null, null, new HashSet<Destination> { a }));
    }

    [Fact]
    public void Arrange_SelectingExcludedRowsKeepsTabGroupStable()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), x = D("X"), y = D("Y"), z = D("Z");
        Destination[] tabBase = [a, b, c];
        Destination[] excludedBase = [x, y, z];

        Assert.Equal([b, c, a, x, y, z], SidebarWheelLayout.Arrange(tabBase, excludedBase, a, null));
        Assert.Equal([b, c, a, y, z, x], SidebarWheelLayout.Arrange(tabBase, excludedBase, a, x));
        Assert.Equal([b, c, a, x, z, y], SidebarWheelLayout.Arrange(tabBase, excludedBase, a, y));
        Assert.Equal([a, c, b, x, z, y], SidebarWheelLayout.Arrange(tabBase, excludedBase, b, y));
    }

    [Fact]
    public void OrderGroup_PutsRecentlyViewedAtTopAndOlderBelow()
    {
        Destination pickle = D("피클"), claude = D("클로드"), notion = D("노션"), chatGpt = D("챗지피티");
        var running = new HashSet<Destination> { pickle, claude, notion, chatGpt };
        var lastViewed = new Dictionary<Destination, long>
        {
            [chatGpt] = 400, // 지금 보고 있음
            [pickle] = 300,  // 방금 전까지 봄 (초시계 0)
            [claude] = 200,  // 5분 전
            [notion] = 100,  // 30분 전
        };
        List<Destination> ordered = SidebarWheelLayout.OrderGroup(
            [notion, pickle, chatGpt, claude], inTabGroup: true, running, lastViewed);
        Assert.Equal([chatGpt, pickle, claude, notion], ordered);
    }

    [Fact]
    public void OrderGroup_PlacesRunningBeforeStoppedAndUnviewedLast()
    {
        Destination runningRecent = D("RunningRecent"), runningOld = D("RunningOld");
        Destination stoppedRecent = D("StoppedRecent"), neverViewed = D("NeverViewed");
        var running = new HashSet<Destination> { runningRecent, runningOld, neverViewed };
        var lastViewed = new Dictionary<Destination, long>
        {
            [stoppedRecent] = 900,
            [runningRecent] = 300,
            [runningOld] = 100,
        };
        List<Destination> ordered = SidebarWheelLayout.OrderGroup(
            [stoppedRecent, neverViewed, runningOld, runningRecent], true, running, lastViewed);
        Assert.Equal([runningRecent, runningOld, neverViewed, stoppedRecent], ordered);
    }

    [Fact]
    public void OrderGroup_FiltersByGroupWithSameRule()
    {
        Destination tab = D("Tab"), excluded = D("Excluded", inTabGroup: false);
        var lastViewed = new Dictionary<Destination, long> { [tab] = 100, [excluded] = 200 };
        Assert.Equal([excluded], SidebarWheelLayout.OrderGroup([tab, excluded], false, null, lastViewed));
        Assert.Equal([tab], SidebarWheelLayout.OrderGroup([tab, excluded], true, null, lastViewed));
    }

    [Fact]
    public void Arrange_RecentRowsStayOnTopAndAttentionRisesAboveAnchor()
    {
        // 위 → 아래: 방금 본 피클 → 점점 오래 안 본 클로드·노션 → 알림 뜬 제미나이 → 지금 보는 챗지피티
        Destination chatGpt = D("챗지피티"), pickle = D("피클"), claude = D("클로드");
        Destination notion = D("노션"), gemini = D("제미나이");
        var running = new HashSet<Destination> { chatGpt, pickle, claude, notion, gemini };
        var lastViewed = new Dictionary<Destination, long>
        {
            [chatGpt] = 500,
            [pickle] = 400,
            [claude] = 300,
            [notion] = 200,
            [gemini] = 100,
        };
        List<Destination> baseOrder = SidebarWheelLayout.OrderGroup(
            [notion, gemini, chatGpt, pickle, claude], true, running, lastViewed);
        List<Destination> arranged = SidebarWheelLayout.Arrange(
            baseOrder, [], chatGpt, null, new HashSet<Destination> { gemini });
        Assert.Equal([pickle, claude, notion, gemini, chatGpt], arranged);
    }

    [Fact]
    public void Arrange_WithExcludedGroupSelected_KeepsTabGroupRecentOrder()
    {
        Destination recent = D("Recent"), older = D("Older"), anchor = D("TabAnchor");
        Destination google = D("Google", inTabGroup: false), other = D("Other", inTabGroup: false);
        var lastViewed = new Dictionary<Destination, long> { [anchor] = 300, [recent] = 250, [older] = 100 };
        List<Destination> tabBase = SidebarWheelLayout.OrderGroup([older, anchor, recent], true,
            new HashSet<Destination> { anchor, recent, older }, lastViewed);
        List<Destination> arranged = SidebarWheelLayout.Arrange(
            tabBase, [google, other], anchor, google, new HashSet<Destination> { google });
        Assert.Equal([recent, older, anchor, other, google], arranged);
    }

    [Fact]
    public void Arrange_RecentOrStoppedRowDoesNotTakeLastSlotFromActiveRow()
    {
        Destination old = D("Old"), active = D("Active"), recent = D("Recent"), stopped = D("Stopped");
        Assert.Equal([old, recent, stopped, active],
            SidebarWheelLayout.Arrange([old, active, recent, stopped], [], active, null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Arrange_AnchorMovesToGroupEndAndOtherRowsKeepTheirRelativeOrder(int anchorIndex)
    {
        Destination[] tabBase = [D("A"), D("B"), D("C")];
        Destination[] excludedBase = [D("X"), D("Y"), D("Z")];
        Destination anchor = tabBase[anchorIndex];
        List<Destination> result = SidebarWheelLayout.Arrange(tabBase, excludedBase, anchor, null);
        Assert.Equal(tabBase.Where(item => item != anchor).Append(anchor).Concat(excludedBase), result);
    }

    [Fact]
    public void Arrange_StacksAttentionDirectlyAboveTheGroupAnchor()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        Destination x = D("X"), y = D("Y");
        var attention = new HashSet<Destination> { c, d, x };
        Assert.Equal([a, e, d, c, b, x, y],
            SidebarWheelLayout.Arrange([a, b, c, d, e], [x, y], b, null, attention));
    }

    [Fact]
    public void Arrange_AllRowsWithAttentionStillLeaveAnchorLast()
    {
        Destination a = D("A"), b = D("B"), c = D("C");
        Assert.Equal([c, b, a],
            SidebarWheelLayout.Arrange([a, b, c], [], a, null, new HashSet<Destination> { a, b, c }));
    }

    [Fact]
    public void Arrange_MissingOrMovedAnchorDoesNotChangeEitherGroup()
    {
        Destination a = D("A"), b = D("B"), x = D("X"), y = D("Y"), removed = D("Removed");
        Assert.Equal([a, b, x, y],
            SidebarWheelLayout.Arrange([a, b], [x, y], x, removed, new HashSet<Destination> { a, x }));
    }

    [Fact]
    public void Arrange_KeepsSeparateDestinationsWithMatchingNames()
    {
        Destination a = D("Same"), b = D("Same"), c = D("Same");
        Assert.Equal([b, c, a], SidebarWheelLayout.Arrange([a, b, c], [], a, null));
    }

    [Fact]
    public void Arrange_SupportsSingleRowAndEmptyGroups()
    {
        Destination a = D("A");
        Assert.Equal([a], SidebarWheelLayout.Arrange([], [a], null, a));
        Assert.Empty(SidebarWheelLayout.Arrange([], [], null, null));
    }

    [Fact]
    public void ExcludedGroup_CollapseLeavesTabRowsVisibleAndExpandsOnExcludedSelection()
    {
        Destination a = D("A"), x = D("X", inTabGroup: false);
        bool collapsed = SidebarWheelLayout.ResolveExcludedCollapsed(true, a);
        Assert.True(collapsed);
        Assert.True(SidebarWheelLayout.IsVisible(a, collapsed));
        Assert.False(SidebarWheelLayout.IsVisible(x, collapsed));

        collapsed = SidebarWheelLayout.ResolveExcludedCollapsed(collapsed, x);
        Assert.False(collapsed);
        Assert.True(SidebarWheelLayout.IsVisible(x, collapsed));
        Assert.False(SidebarWheelLayout.ResolveExcludedCollapsed(collapsed, a));
    }
}
