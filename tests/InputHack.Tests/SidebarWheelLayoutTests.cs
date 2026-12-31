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

    [Fact]
    public void ResolveFocusIndex_UsesActiveWhenPresent()
    {
        Assert.Equal(1, SidebarWheelLayout.ResolveFocusIndex(new[] { true, true, false }, 1));
        Assert.Equal(2, SidebarWheelLayout.ResolveFocusIndex(new[] { true, false, false }, 2));
    }

    [Fact]
    public void ResolveFocusIndex_FallsBackToLastTabGroupItemWhenNoActive()
    {
        // 초기 로딩(현재 탭 없음): Tab 전환 그룹의 마지막 항목이 기준.
        Assert.Equal(1, SidebarWheelLayout.ResolveFocusIndex(new[] { true, true, false, false }, -1));
        // Tab 전환 그룹 항목이 없으면 목록의 마지막 항목.
        Assert.Equal(2, SidebarWheelLayout.ResolveFocusIndex(new[] { false, false, false }, -1));
        // 빈 목록.
        Assert.Equal(-1, SidebarWheelLayout.ResolveFocusIndex(Array.Empty<bool>(), -1));
        // 범위를 벗어난 activeIndex도 무시하고 대체 기준을 쓴다.
        Assert.Equal(1, SidebarWheelLayout.ResolveFocusIndex(new[] { true, true, false }, 9));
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
    public void Arrange_ActiveInMiddle_PutsActiveSecondToLastAndJustViewedAtBottom()
    {
        // 현재 탭은 뒤에서 두 번째 칸에 두고, 방금 본 탭(baseOrder의 마지막 = 가장 최근)은 그룹 맨 아래에 둔다.
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e), List(), c);
        Assert.Equal("A,B,D,C,E", Names(result));
        Assert.True(ReferenceEquals(result[^2], c));
        Assert.True(ReferenceEquals(result[^1], e));
    }

    [Fact]
    public void Arrange_ActiveFirst_PutsPreviousTabAtBottom()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e), List(), a);
        Assert.Equal("B,C,D,A,E", Names(result));
        Assert.True(ReferenceEquals(result[^2], a));
    }

    [Fact]
    public void Arrange_ActiveLast_PutsPreviousTabBelowActive()
    {
        // 현재 탭이 최근 본 순서의 맨 뒤면, 그 바로 전에 본 탭이 그 아래 맨 끝으로 간다.
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e), List(), e);
        Assert.Equal("A,B,C,E,D", Names(result));
        Assert.True(ReferenceEquals(result[^2], e));
        Assert.True(ReferenceEquals(result[^1], d));
    }

    [Fact]
    public void Arrange_SwitchFromPickleToChatGpt_PutsPickleAtTheBottom()
    {
        // 오래 안 본 순서(LastViewed 오래된 순) 기준 목록: Muse, repos, 피클, 챗지피티.
        // 피클을 보다가 챗지피티로 넘어온 순간 — 챗지피티는 기준점(뒤에서 두 번째), 피클은 그룹 맨 아래.
        Destination muse = D("Muse"), repos = D("repos"), pickle = D("피클"), chatgpt = D("챗지피티");
        var baseOrder = List(muse, repos, pickle, chatgpt);

        var result = SidebarWheelLayout.Arrange(baseOrder, List(), chatgpt);

        Assert.Equal("Muse,repos,챗지피티,피클", Names(result));
        Assert.True(ReferenceEquals(result[^2], chatgpt)); // 현재 보는 탭: 기준점 72%, 100% 스케일
        Assert.True(ReferenceEquals(result[^1], pickle));  // 방금 본 탭: 그룹 맨 아래
    }

    [Fact]
    public void Arrange_SwitchBackAndForth_MostRecentlyViewedGoesBelowActive()
    {
        // 챗지피티를 보다가 피클로 돌아오면, 이번엔 챗지피티가 그룹 맨 아래로 간다.
        Destination muse = D("Muse"), repos = D("repos"), pickle = D("피클"), chatgpt = D("챗지피티");
        // 피클을 보는 중에는 피클의 LastViewed가 가장 최신이므로 baseOrder 끝이 [챗지피티, 피클].
        var baseOrder = List(muse, repos, chatgpt, pickle);

        var result = SidebarWheelLayout.Arrange(baseOrder, List(), pickle);

        Assert.Equal("Muse,repos,피클,챗지피티", Names(result));
        Assert.True(ReferenceEquals(result[^2], pickle));
        Assert.True(ReferenceEquals(result[^1], chatgpt));
    }

    [Fact]
    public void Arrange_Attention_GoesDirectlyAboveActiveFirst()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e), List(), c,
            new HashSet<Destination> { e });
        Assert.Equal("A,B,E,C,D", Names(result));
        int center = result.IndexOf(c);
        Assert.Equal(center - 1, result.IndexOf(e)); // 현재 탭 바로 위(-1칸)
        Assert.True(ReferenceEquals(result[^1], d)); // 방금 본 탭은 맨 아래
    }

    [Fact]
    public void Arrange_TwoAttention_StackUpwardNearestFirst()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e), List(), c,
            new HashSet<Destination> { d, e });
        // 기본 순서에서 D가 E보다 앞이므로 D는 -1(바로 위), E는 -2(그 위)
        Assert.Equal("A,E,D,C,B", Names(result));
        int center = result.IndexOf(c);
        Assert.Equal(center - 1, result.IndexOf(d));
        Assert.Equal(center - 2, result.IndexOf(e));
        Assert.True(ReferenceEquals(result[^1], b)); // 빨간 점이 아닌 가장 최근 항목이 맨 아래
    }

    [Fact]
    public void Arrange_ThreeAttention_AllAboveByDistance()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D"), e = D("E"), f = D("F"), g = D("G");
        var result = SidebarWheelLayout.Arrange(List(a, b, c, d, e, f, g), List(), d,
            new HashSet<Destination> { e, f, g });
        Assert.Equal("A,B,G,F,E,D,C", Names(result));
        int center = result.IndexOf(d);
        Assert.Equal(center - 1, result.IndexOf(e));
        Assert.Equal(center - 2, result.IndexOf(f));
        Assert.Equal(center - 3, result.IndexOf(g));
        // 빨간 점이 아닌 항목은 원래 정렬 순서(A,B)를 지켜 위쪽에 쌓이고, 가장 최근 항목 C가 맨 아래다.
        Assert.Equal("A,B", Names(result.Take(2)));
        Assert.True(ReferenceEquals(result[^1], c));
    }

    [Fact]
    public void Arrange_AttentionInOtherGroup_DoesNotCrossGroupBoundary()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), x = D("X"), y = D("Y");
        var result = SidebarWheelLayout.Arrange(List(a, b, c), List(x, y), b,
            new HashSet<Destination> { y });
        Assert.Equal("A,B,C,X,Y", Names(result));
        // Tab 전환 그룹이 항상 먼저 오고, 다른 그룹의 빨간 점은 위로 끌어오지 않는다.
        Assert.True(ReferenceEquals(result[0], a));
        Assert.True(ReferenceEquals(result[1], b));
        Assert.True(ReferenceEquals(result[2], c));
        Assert.True(ReferenceEquals(result[3], x));
        Assert.True(ReferenceEquals(result[4], y));
    }

    [Fact]
    public void Arrange_ActiveInExcludedGroup_KeepsTabBaseAndAnchorsExcluded()
    {
        Destination a = D("A"), b = D("B"), x = D("X"), y = D("Y"), z = D("Z");
        var result = SidebarWheelLayout.Arrange(List(a, b), List(x, y, z), x);
        Assert.Equal("A,B,Y,X,Z", Names(result));
        Assert.True(ReferenceEquals(result[^2], x));
        Assert.True(ReferenceEquals(result[^1], z));
    }

    [Fact]
    public void Arrange_JustViewedTabStaysAtGroupBottom_ExcludedGroupAfterIt()
    {
        // 현재 탭이 Tab 그룹에 있으면 방금 본 탭이 그 그룹 맨 아래에 오고, 제외 그룹은 그 아래에 남는다.
        Destination a = D("A"), b = D("B"), x = D("X"), y = D("Y");
        var result = SidebarWheelLayout.Arrange(List(a, b), List(x, y), b);
        Assert.Equal("B,A,X,Y", Names(result));
        Assert.True(ReferenceEquals(result[0], b));
        Assert.True(ReferenceEquals(result[1], a)); // 방금 본 탭이 Tab 그룹 맨 아래
        Assert.True(ReferenceEquals(result[2], x));
    }

    [Fact]
    public void Arrange_SingleAndEmpty()
    {
        Destination a = D("A");
        Assert.Equal("A", Names(SidebarWheelLayout.Arrange(List(a), List(), a)));
        Assert.Equal("", Names(SidebarWheelLayout.Arrange(List(), List(), null)));
    }

    [Fact]
    public void Arrange_TwoItems_ActiveStaysAboveJustViewed()
    {
        Destination a = D("A"), b = D("B");
        var result = SidebarWheelLayout.Arrange(List(a, b), List(), a);
        Assert.Equal("A,B", Names(result));
    }
}
