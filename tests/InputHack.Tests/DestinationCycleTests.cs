using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class DestinationCycleTests
{
    private static Destination D(string name) => new() { Name = name };

    /// <summary>
    /// 실앱의 사이드바 표시 순서(Order → Arrange)와 같다.
    /// Order: 실행 중 먼저, 같은 실행 상태끼리 LastViewed 내림차순. Arrange: 현재 탭을 맨 아래로.
    /// </summary>
    private static List<Destination> DisplayOrder(
        IReadOnlyList<Destination> running,
        Destination? active,
        Dictionary<Destination, long> lastViewed)
    {
        List<Destination> baseOrder = SidebarWheelLayout.Order(running, running.ToHashSet(), lastViewed);
        return SidebarWheelLayout.Arrange(baseOrder, active);
    }

    [Fact]
    public void NextTarget_NextPicksOldestNotSelected()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D");
        IReadOnlyList<Destination> running = [b, c, d, a];
        var lastViewed = new Dictionary<Destination, long> { [a] = 400, [b] = 300, [c] = 200, [d] = 100 };
        // 현재 A(가장 최근) → 가장 오래 안 본 D.
        Assert.Same(d, DestinationCycle.NextTarget(running, a, 1, lastViewed));
        // 현재 D(가장 오래됨) → 다음으로 오래된 C.
        Assert.Same(c, DestinationCycle.NextTarget(running, d, 1, lastViewed));
    }

    [Fact]
    public void NextTarget_PreviousPicksMostRecentlyViewedNotSelected()
    {
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D");
        IReadOnlyList<Destination> running = [a, b, c, d];
        var lastViewed = new Dictionary<Destination, long> { [a] = 400, [b] = 300, [c] = 200, [d] = 100 };
        // Alt+Tab의 직전 창처럼 방금 보던 탭으로 돌아간다.
        Assert.Same(b, DestinationCycle.NextTarget(running, a, -1, lastViewed));
        Assert.Same(a, DestinationCycle.NextTarget(running, c, -1, lastViewed));
    }

    [Fact]
    public void NextTarget_RepeatedNextVisitsEveryTabWithoutPingPong()
    {
        // 4개 탭이 최신 → 오래됨 순 [A, B, C, D]. 지금 A를 보고 있다.
        Destination a = D("A"), b = D("B"), c = D("C"), d = D("D");
        IReadOnlyList<Destination> running = [a, b, c, d];
        long now = 400;
        var lastViewed = new Dictionary<Destination, long> { [a] = 400, [b] = 300, [c] = 200, [d] = 100 };
        Destination? current = a;
        var visited = new List<Destination>();
        for (int press = 0; press < 4; press++)
        {
            // 매 단계마다 현재 탭이 맨 아래로 내려가는 재정렬을 다시 계산한다.
            List<Destination> display = DisplayOrder(running, current, lastViewed);
            Destination? next = DestinationCycle.NextTarget(display, current, 1, lastViewed);
            Assert.NotNull(next);
            visited.Add(next!);
            current = next;
            now += 100;
            lastViewed[current] = now; // 선택 직후 그 탭의 LastViewed가 갱신된다.
        }

        // 전부 한 번씩 방문 — 2개만 왕복(핑퐁)하지 않는다.
        Assert.Equal([d, c, b, a], visited);
        Assert.Equal(4, visited.Distinct().Count());

        // 한 바퀴 더 돌면 같은 순서로 다시 시작한다(D).
        List<Destination> displayAgain = DisplayOrder(running, current, lastViewed);
        Assert.Same(d, DestinationCycle.NextTarget(displayAgain, current, 1, lastViewed));
    }

    [Fact]
    public void NextTarget_NoRunningTargets_ReturnsNull()
    {
        Assert.Null(DestinationCycle.NextTarget([], D("A"), 1, null));
        Assert.Null(DestinationCycle.NextTarget([], null, -1, new Dictionary<Destination, long>()));
    }

    [Fact]
    public void NextTarget_SingleRunningTarget_IsNullWhenAlreadySelected()
    {
        Destination a = D("A");
        var lastViewed = new Dictionary<Destination, long> { [a] = 100 };
        Assert.Null(DestinationCycle.NextTarget([a], a, 1, lastViewed));
        Assert.Null(DestinationCycle.NextTarget([a], a, -1, lastViewed));
        // 선택된 탭이 없으면(초기화 직후 등) 그 하나를 고른다.
        Assert.Same(a, DestinationCycle.NextTarget([a], null, 1, lastViewed));
        Assert.Same(a, DestinationCycle.NextTarget([a], D("Unknown"), -1, lastViewed));
    }

    [Fact]
    public void NextTarget_TwoRunningTargets_Alternate()
    {
        Destination a = D("A"), b = D("B");
        var lastViewed = new Dictionary<Destination, long> { [a] = 200, [b] = 100 };
        Assert.Same(b, DestinationCycle.NextTarget([a, b], a, 1, lastViewed));
        Assert.Same(a, DestinationCycle.NextTarget([a, b], b, 1, lastViewed));
        // b를 본 뒤에는 이전이 방금 보던 A로 간다.
        lastViewed[b] = 300;
        Assert.Same(a, DestinationCycle.NextTarget([a, b], b, -1, lastViewed));
    }

    [Fact]
    public void NextTarget_MissingLastViewed_TreatedAsOldest()
    {
        Destination a = D("A"), b = D("B"), unread = D("C");
        var lastViewed = new Dictionary<Destination, long> { [a] = 200, [b] = 100 };
        // 기록 없는 C를 가장 오래된 것으로 보아 다음의 대상으로 고른다.
        Assert.Same(unread, DestinationCycle.NextTarget([a, b, unread], a, 1, lastViewed));
        // 기록이 하나도 없으면 targets 순서상 먼저 나온 후보를 고른다.
        Assert.Same(b, DestinationCycle.NextTarget([a, b, unread], a, 1, null));
        // 이전(가장 최근)은 기록 있는 탭 중 가장 최근을 고른다.
        Assert.Same(b, DestinationCycle.NextTarget([unread, a, b], a, -1, lastViewed));
    }

    [Fact]
    public void NextTarget_SkipsExcludedTabs()
    {
        // InCycle == false 탭은 실행 중이고 가장 오래 안 봤어도 다음/이전 후보에서 빠진다.
        Destination a = D("A"), b = D("B"), excluded = D("Excluded");
        excluded.InCycle = false;
        var lastViewed = new Dictionary<Destination, long> { [a] = 300, [b] = 100, [excluded] = 1 };
        Assert.Same(b, DestinationCycle.NextTarget([a, b, excluded], a, 1, lastViewed));
        Assert.Same(a, DestinationCycle.NextTarget([a, b, excluded], b, -1, lastViewed));
    }

    [Fact]
    public void NextTarget_FromExcludedTab_MovesToCycleTargets()
    {
        // 구분선 아래 탭을 보고 있다가 다음을 누르면 순환 대상 중 가장 오래된 탭,
        // 이전을 누르면 순환 대상 중 방금 보던(가장 최근) 탭으로 간다.
        Destination a = D("A"), b = D("B"), c = D("C"), excluded = D("Excluded");
        excluded.InCycle = false;
        var lastViewed = new Dictionary<Destination, long>
        {
            [a] = 300,
            [b] = 200,
            [c] = 100,
            [excluded] = 400,
        };
        IReadOnlyList<Destination> display = DisplayOrder([a, b, c, excluded], excluded, lastViewed);
        Assert.Same(c, DestinationCycle.NextTarget(display, excluded, 1, lastViewed));
        Assert.Same(a, DestinationCycle.NextTarget(display, excluded, -1, lastViewed));
    }

    [Fact]
    public void NextTarget_OnlyExcludedTargets_ReturnsNull()
    {
        Destination x = D("X"), y = D("Y");
        x.InCycle = false;
        y.InCycle = false;
        Assert.Null(DestinationCycle.NextTarget([x, y], x, 1, new Dictionary<Destination, long>()));
        Assert.Null(DestinationCycle.NextTarget([x, y], x, -1, new Dictionary<Destination, long>()));
    }
}
