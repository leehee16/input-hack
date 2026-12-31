using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class SidebarWheelLayoutTests
{
    private static Destination D(string name) => new() { Name = name };

    [Theory]
    [InlineData(-3)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(9)]
    public void LookForDistance_AllTabsKeepSameScaleAndOpacity(int distance)
    {
        // 거리별 축소·투명도 없이 모든 탭이 동일한 크기(1.00)와 선명도(1.00)로 보인다.
        SidebarWheelLayout.WheelLook look = SidebarWheelLayout.LookForDistance(distance);
        Assert.Equal(1.00, look.Scale, 4);
        Assert.Equal(1.00, look.Opacity, 4);
        Assert.Equal(new SidebarWheelLayout.WheelLook(1.00, 1.00), look);
    }

    [Fact]
    public void LookForDistance_DoesNotVaryByDistance()
    {
        SidebarWheelLayout.WheelLook center = SidebarWheelLayout.LookForDistance(0);
        for (int distance = 1; distance <= 12; distance++)
            Assert.Equal(center, SidebarWheelLayout.LookForDistance(distance));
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
    public void ResolveFocusIndex_UsesActiveRow()
    {
        Destination a = D("A"), b = D("B"), c = D("C");
        Assert.Equal(0, SidebarWheelLayout.ResolveFocusIndex([a, b, c], a));
        Assert.Equal(2, SidebarWheelLayout.ResolveFocusIndex([a, b, c], c));
    }

    [Fact]
    public void ResolveFocusIndex_FirstLoadUsesLastRow()
    {
        Destination a = D("A"), b = D("B");
        Assert.Equal(1, SidebarWheelLayout.ResolveFocusIndex([a, b], null));
        Assert.Equal(1, SidebarWheelLayout.ResolveFocusIndex([a, b], D("Unknown")));
        Assert.Equal(-1, SidebarWheelLayout.ResolveFocusIndex([], null));
    }

    [Fact]
    public void Order_PutsRecentlyViewedAtTopAndOlderBelow()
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
        List<Destination> ordered = SidebarWheelLayout.Order(
            [notion, pickle, chatGpt, claude], running, lastViewed);
        Assert.Equal([chatGpt, pickle, claude, notion], ordered);
    }

    [Fact]
    public void Order_PlacesRunningBeforeStoppedAndUnviewedLast()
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
        List<Destination> ordered = SidebarWheelLayout.Order(
            [stoppedRecent, neverViewed, runningOld, runningRecent], running, lastViewed);
        Assert.Equal([runningRecent, runningOld, neverViewed, stoppedRecent], ordered);
    }

    [Fact]
    public void Order_WithoutRunningInfo_KeepsLastViewedDescending()
    {
        Destination a = D("A"), b = D("B"), c = D("C");
        var lastViewed = new Dictionary<Destination, long> { [a] = 100, [b] = 300, [c] = 200 };
        Assert.Equal([b, c, a], SidebarWheelLayout.Order([a, b, c], null, lastViewed));
        Assert.Equal([a, b, c], SidebarWheelLayout.Order([a, b, c], null, null));
    }

    [Fact]
    public void Arrange_RecentRowsStayOnTopAndAnchorGoesLast()
    {
        // 위 → 아래: 방금 본 피클 → 점점 오래 안 본 클로드·노션·제미나이 → 지금 보는 챗지피티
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
        List<Destination> baseOrder = SidebarWheelLayout.Order(
            [notion, gemini, chatGpt, pickle, claude], running, lastViewed);
        List<Destination> arranged = SidebarWheelLayout.Arrange(baseOrder, chatGpt);
        Assert.Equal([pickle, claude, notion, gemini, chatGpt], arranged);
    }

    [Fact]
    public void Arrange_AlertedRowIsNotPromoted_KeepsLastViewedPosition()
    {
        // 알림(빨간 점, HasReply)은 표시만 하고 정렬에 쓰지 않는다.
        // 가장 오래 안 본 제미나이에 알림이 떠 있어도 LastViewed 순서 그대로 맨 아래(현재 탭 바로 위)에 남는다.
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
        List<Destination> ordered = SidebarWheelLayout.Order(
            [notion, gemini, chatGpt, pickle, claude], running, lastViewed);
        List<Destination> arranged = SidebarWheelLayout.Arrange(ordered, chatGpt);
        int alertedIndex = arranged.IndexOf(gemini);
        int notionIndex = arranged.IndexOf(notion);
        Assert.Equal([pickle, claude, notion, gemini, chatGpt], arranged);
        Assert.True(alertedIndex > notionIndex); // 최근에 본 탭들 위로 끌어올려지지 않는다.
    }

    [Fact]
    public void Arrange_WithoutAnchorKeepsBaseOrder()
    {
        Destination a = D("A"), b = D("B"), c = D("C");
        Assert.Equal([a, b, c], SidebarWheelLayout.Arrange([a, b, c], null));
    }

    [Fact]
    public void Arrange_MissingAnchorKeepsBaseOrder()
    {
        Destination a = D("A"), b = D("B"), removed = D("Removed");
        Assert.Equal([a, b], SidebarWheelLayout.Arrange([a, b], removed));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Arrange_AnchorMovesToEndAndOtherRowsKeepTheirRelativeOrder(int anchorIndex)
    {
        Destination[] baseOrder = [D("A"), D("B"), D("C")];
        Destination anchor = baseOrder[anchorIndex];
        List<Destination> result = SidebarWheelLayout.Arrange(baseOrder, anchor);
        Assert.Equal(baseOrder.Where(item => item != anchor).Append(anchor), result);
    }

    [Fact]
    public void Arrange_KeepsSeparateDestinationsWithMatchingNames()
    {
        Destination a = D("Same"), b = D("Same"), c = D("Same");
        Assert.Equal([b, c, a], SidebarWheelLayout.Arrange([a, b, c], a));
    }

    [Fact]
    public void Arrange_SupportsSingleRowAndEmptyList()
    {
        Destination a = D("A");
        Assert.Equal([a], SidebarWheelLayout.Arrange([a], a));
        Assert.Empty(SidebarWheelLayout.Arrange([], null));
    }

    [Fact]
    public void Order_SeparatesExcludedBelowInRegistrationOrder()
    {
        // 실행 중·최근 본 순서와 무관하게 InCycle == false 항목은 맨 아래로, 등록 순서 그대로 나뉜다.
        Destination recent = D("Recent"), old = D("Old"), excludedNew = D("ExcludedNew"), excludedOld = D("ExcludedOld");
        excludedNew.InCycle = false;
        excludedOld.InCycle = false;
        var running = new HashSet<Destination> { recent, old, excludedNew };
        var lastViewed = new Dictionary<Destination, long>
        {
            [recent] = 300,
            [old] = 100,
            [excludedNew] = 900,
        };
        List<Destination> ordered = SidebarWheelLayout.Order([excludedNew, old, recent, excludedOld], running, lastViewed);
        Assert.Equal([recent, old, excludedNew, excludedOld], ordered);
        Assert.Equal(2, SidebarWheelLayout.SeparatorIndex(ordered));
    }

    [Fact]
    public void Arrange_CycleAnchorStaysAboveExcludedRows()
    {
        // 현재 탭 기준점은 위쪽(InCycle) 목록의 맨 아래에만 둔다. 구분선 아래 항목은 그대로 남는다.
        Destination a = D("A"), b = D("B"), x = D("X"), y = D("Y");
        x.InCycle = false;
        y.InCycle = false;
        List<Destination> arranged = SidebarWheelLayout.Arrange([a, b, x, y], a);
        Assert.Equal([b, a, x, y], arranged);
        Assert.Equal(2, SidebarWheelLayout.SeparatorIndex(arranged));
    }

    [Fact]
    public void Arrange_ExcludedAnchorDoesNotTouchTopOrder()
    {
        // 구분선 아래 항목을 보고 있어도 위쪽 목록 순서·기준점은 그대로다.
        Destination a = D("A"), b = D("B"), x = D("X"), y = D("Y");
        x.InCycle = false;
        y.InCycle = false;
        Destination[] order = [a, b, x, y];
        Assert.Equal([a, b, x, y], SidebarWheelLayout.Arrange(order, x));
        Assert.Equal([a, b, x, y], SidebarWheelLayout.Arrange(order, y));
    }

    [Fact]
    public void SeparatorIndex_OnlyWhenBothGroupsExist()
    {
        Destination a = D("A"), b = D("B"), x = D("X");
        x.InCycle = false;
        Assert.Equal(-1, SidebarWheelLayout.SeparatorIndex([a, b]));
        Assert.Equal(2, SidebarWheelLayout.SeparatorIndex([a, b, x]));
        // 순환 대상이 없이 전부 구분선 아래면 구분선을 두지 않는다.
        x.InCycle = false;
        Assert.Equal(-1, SidebarWheelLayout.SeparatorIndex([x]));
        Assert.Equal(-1, SidebarWheelLayout.SeparatorIndex([]));
    }
}
