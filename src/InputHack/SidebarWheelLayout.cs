namespace InputHack;

/// <summary>
/// 사이드바 "하단 기준점" 표시 계산.
/// 모든 탭은 거리와 무관하게 같은 크기·선명도로 보인다.
/// WPF에 의존하지 않는 순수 함수 모음이라 단위 테스트로 검증한다.
/// </summary>
public static class SidebarWheelLayout
{
    /// <summary>
    /// 기본 정렬 순서를 만든다. 순환 대상(InCycle == true) 목적지를 먼저 두고, 실행 중인 목적지를
    /// 그 안에서 먼저 두며, 같은 실행 상태끼리는 최근에 본 순서(내림차순)로 놓는다 — 방금 본 탭(초시계 0)이
    /// 맨 위, 오래 안 본 탭이 아래다. 본 적 없는 목적지(기록 없음)는 뒤로 보낸다.
    /// 순환에서 뺀(InCycle == false) 목적지는 그 아래에 등록 순서 그대로 조용히 나열한다.
    /// </summary>
    public static List<Destination> Order(
        IEnumerable<Destination> destinations,
        IReadOnlySet<Destination>? running,
        IReadOnlyDictionary<Destination, long>? lastViewed)
    {
        var items = destinations as IReadOnlyList<Destination> ?? destinations.ToList();
        List<Destination> ordered = items
            .Where(destination => destination.InCycle)
            .OrderByDescending(destination => running?.Contains(destination) == true)
            .ThenByDescending(destination => lastViewed is not null &&
                lastViewed.TryGetValue(destination, out long viewedAt) ? viewedAt : long.MinValue)
            .ToList();
        ordered.AddRange(items.Where(destination => !destination.InCycle));
        return ordered;
    }

    /// <summary>
    /// 사이드바에 얇은 구분선을 넣을 위치. 순환 대상(InCycle == true) 아래에 순환에서 뺀
    /// 항목이 1개 이상 있을 때만 그 첫 항목의 인덱스를 돌려주고, 아니면 -1이다.
    /// </summary>
    public static int SeparatorIndex(IReadOnlyList<Destination> ordered)
    {
        for (int index = 0; index < ordered.Count; index++)
        {
            if (!ordered[index].InCycle)
                return index > 0 ? index : -1;
        }
        return -1;
    }

    /// <summary>
    /// 현재 탭(휠 중심)을 놓는 사이드바 뷰포트 세로 기준점. 0=맨 위, 1=맨 아래.
    /// 중앙(0.5)보다 아래인 72% 지점에 두어 다른 항목이 위쪽으로 쌓여 보이게 한다.
    /// </summary>
    public const double AnchorFraction = 0.72;

    /// <summary>휠 중심(현재 탭)에서의 거리별 표시 배율과 불투명도.</summary>
    public readonly record struct WheelLook(double Scale, double Opacity);

    /// <summary>
    /// 중심에서의 거리(칸)에 따른 표시 배율·불투명도.
    /// 거리별 축소·투명도 없이 모든 탭이 동일하게 Scale 1.00, Opacity 1.00이다.
    /// </summary>
    public static WheelLook LookForDistance(int distance) => new(1.00, 1.00);

    /// <summary>뷰포트 높이에 대한 휠 중심의 기준 y 좌표(px).</summary>
    public static double AnchorY(double viewportHeight) => viewportHeight * AnchorFraction;

    /// <summary>
    /// 휠 중심 항목을 기준점(<see cref="AnchorFraction"/>)에 맞추기 위해 IconStack 위·아래에 더할 여백.
    /// <paramref name="above"/>/<paramref name="below"/>는 여백을 빼고 잰 중심 항목 위·아래 콘텐츠 높이다.
    /// </summary>
    public static (double TopPad, double BottomPad) ComputeAnchorPads(
        double viewportHeight, double above, double boundsHeight, double below)
    {
        if (!(viewportHeight > 0))
            return (0, 0);
        double anchorY = AnchorY(viewportHeight);
        double topPad = Math.Max(0, anchorY - boundsHeight / 2 - above);
        double bottomPad = Math.Max(0, viewportHeight - anchorY - boundsHeight / 2 - below);
        return (topPad, bottomPad);
    }

    /// <summary>
    /// 휠 중심 항목의 중심을 기준점에 맞추는 스크롤 오프셋(0~maxOffset 범위로 제한).
    /// </summary>
    public static double ComputeScrollOffset(
        double viewportHeight, double paddedBoundsTop, double boundsHeight, double maxOffset)
    {
        if (!(viewportHeight > 0))
            return 0;
        double target = paddedBoundsTop + boundsHeight / 2 - AnchorY(viewportHeight);
        return Math.Clamp(target, 0, Math.Max(0, maxOffset));
    }

    /// <summary>
    /// 휠 중심(거리 0)으로 삼을 항목의 위치. 현재 탭이 있으면 그 위치, 없으면(초기 로딩 등) 목록의 마지막 항목이다.
    /// 목록이 비어 있으면 -1.
    /// </summary>
    public static int ResolveFocusIndex(IReadOnlyList<Destination> visibleRows, Destination? active)
    {
        for (int index = 0; index < visibleRows.Count; index++)
        {
            if (ReferenceEquals(visibleRows[index], active))
                return index;
        }
        return visibleRows.Count - 1;
    }

    /// <summary>
    /// 지금 보고 있는 탭(anchor)을 위쪽(순환 대상) 목록의 기준점 자리인 맨 아래에 둔다.
    /// 나머지 항목은 기본 순서(실행 중 먼저 → 최근에 본 순서)를 그대로 유지하며,
    /// 알림(빨간 점)은 표시만 할 뿐 순서나 위치를 바꾸지 않는다.
    /// 순환에서 뺀(InCycle == false) 탭을 보고 있을 때는 위쪽 목록을 절대 건드리지 않는다.
    /// 기준 탭이 없으면 기본 순서를 그대로 돌려준다.
    /// </summary>
    public static List<Destination> Arrange(
        IReadOnlyList<Destination> baseOrder,
        Destination? anchor)
    {
        var result = new List<Destination>(baseOrder.Count);
        if (anchor is null || !anchor.InCycle || !baseOrder.Contains(anchor))
        {
            result.AddRange(baseOrder);
            return result;
        }

        foreach (Destination item in baseOrder)
        {
            if (item.InCycle && !ReferenceEquals(item, anchor))
                result.Add(item);
        }
        result.Add(anchor);
        foreach (Destination item in baseOrder)
        {
            if (!item.InCycle)
                result.Add(item);
        }
        return result;
    }
}
