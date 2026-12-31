namespace InputHack;

/// <summary>
/// 사이드바 "하단 기준점 + 거리별 축소(휠)" 표시 계산.
/// WPF에 의존하지 않는 순수 함수 모음이라 단위 테스트로 검증한다.
/// </summary>
public static class SidebarWheelLayout
{
    /// <summary>
    /// 현재 탭(휠 중심)을 놓는 사이드바 뷰포트 세로 기준점. 0=맨 위, 1=맨 아래.
    /// 중앙(0.5)보다 아래인 72% 지점에 두어 다른 항목이 위쪽으로 쌓여 보이게 한다.
    /// </summary>
    public const double AnchorFraction = 0.72;

    /// <summary>휠 중심(현재 탭)에서의 거리별 표시 배율과 불투명도.</summary>
    public readonly record struct WheelLook(double Scale, double Opacity);

    /// <summary>
    /// 중심에서의 거리(칸)에 따른 표시 배율·불투명도.
    /// d=0(현재 탭) 1.00/1.00, d=1 0.92/0.94, d=2 0.85/0.84, d≥3 0.78/0.72.
    /// </summary>
    public static WheelLook LookForDistance(int distance) => distance switch
    {
        <= 0 => new WheelLook(1.00, 1.00),
        1 => new WheelLook(0.92, 0.94),
        2 => new WheelLook(0.85, 0.84),
        _ => new WheelLook(0.78, 0.72),
    };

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
    /// 휠 중심(거리 0)으로 삼을 항목의 위치. 현재 탭이 있으면 그 위치,
    /// 없으면(초기 로딩 등) Tab 전환 그룹의 마지막 항목, 그것도 없으면 목록의 마지막 항목이다.
    /// 목록이 비어 있으면 -1.
    /// </summary>
    public static int ResolveFocusIndex(IReadOnlyList<bool> inTabGroup, int activeIndex)
    {
        if (inTabGroup.Count == 0)
            return -1;
        if (activeIndex >= 0 && activeIndex < inTabGroup.Count)
            return activeIndex;
        for (int index = inTabGroup.Count - 1; index >= 0; index--)
        {
            if (inTabGroup[index])
                return index;
        }
        return inTabGroup.Count - 1;
    }

    /// <summary>
    /// 사이드바에 표시할 목적지 순서를 정한다.
    /// <list type="bullet">
    /// <item>Tab 전환 그룹(<paramref name="tabBase"/>)은 항상 제외 그룹(<paramref name="excludedBase"/>)보다
    /// 위에 온다.</item>
    /// <item>현재 탭(<paramref name="active"/>)이 속한 그룹은 active를 뒤에서 두 번째 칸(기준점)에 두고,
    /// 방금 전까지 보던 탭(baseOrder에서 가장 뒤 — 즉 <c>LastViewed</c>가 가장 최신인 다른 항목)을
    /// 그룹 맨 아래(마지막 칸)에 둔다. 오래 안 본 항목은 그 위쪽으로 쌓인다.</item>
    /// <item>빨간 점이 켜진 항목(<paramref name="attention"/>)은 active 바로 위(-1)부터 한 칸씩 위로(-2, -3…)
    /// 우선 배치하고, 나머지는 원래 정렬 순서를 지켜 남은 자리를 위에서 아래로 채운다.</item>
    /// <item>active가 없거나 목록에 없으면 두 그룹의 기본 정렬 순서를 그대로 쓴다.</item>
    /// </list>
    /// </summary>
    public static List<Destination> Arrange(
        IReadOnlyList<Destination> tabBase,
        IReadOnlyList<Destination> excludedBase,
        Destination? active,
        IReadOnlySet<Destination>? attention = null)
    {
        var result = new List<Destination>(tabBase.Count + excludedBase.Count);
        if (active is not null && ContainsReference(tabBase, active))
        {
            result.AddRange(ArrangeActiveGroup(tabBase, active, attention));
            result.AddRange(excludedBase);
        }
        else if (active is not null && ContainsReference(excludedBase, active))
        {
            result.AddRange(tabBase);
            result.AddRange(ArrangeActiveGroup(excludedBase, active, attention));
        }
        else
        {
            result.AddRange(tabBase);
            result.AddRange(excludedBase);
        }
        return result;
    }

    private static bool ContainsReference(IReadOnlyList<Destination> items, Destination target)
    {
        for (int i = 0; i < items.Count; i++)
            if (ReferenceEquals(items[i], target))
                return true;
        return false;
    }

    private static List<Destination> ArrangeActiveGroup(
        IReadOnlyList<Destination> baseOrder, Destination active, IReadOnlySet<Destination>? attention)
    {
        int count = baseOrder.Count;
        if (count <= 1)
            return baseOrder.ToList();

        // 현재 탭은 뒤에서 두 번째 칸(기준점)에 두고, 그 아래 마지막 칸에 방금 전까지 보던 탭을 둔다.
        // 그러면 현재 탭이 기준점(72%)에 100% 크기로 있고, 방금 본 탭이 그 아래 맨 끝에 온다.
        int anchor = count - 2;
        var result = new Destination?[count];
        result[anchor] = active;

        var attentionItems = new List<Destination>();
        var normalItems = new List<Destination>();
        foreach (Destination item in baseOrder)
        {
            if (ReferenceEquals(item, active))
                continue;
            if (attention is not null && attention.Contains(item))
                attentionItems.Add(item);
            else
                normalItems.Add(item);
        }

        // 그룹 맨 아래(마지막 칸)는 방금 본 탭 — baseOrder에서 가장 뒤(LastViewed 최신)에 있는 항목이다.
        // 빨간 점 항목은 현재 탭 위로 우선 배치하므로, 아래 칸은 빨간 점이 아닌 항목 중 가장 최신으로 고른다.
        Destination bottom;
        if (normalItems.Count > 0)
        {
            bottom = normalItems[^1];
            normalItems.RemoveAt(normalItems.Count - 1);
        }
        else
        {
            bottom = attentionItems[^1];
            attentionItems.RemoveAt(attentionItems.Count - 1);
        }
        result[count - 1] = bottom;

        // 기준점 바로 위(-1)부터 한 칸씩 위로(-2, -3, …) 빨간 점 항목을 우선 채운다.
        int placedAttention = 0;
        for (int index = 0; index < attentionItems.Count && anchor - 1 - index >= 0; index++)
        {
            result[anchor - 1 - index] = attentionItems[index];
            placedAttention = index + 1;
        }

        // 남은 항목은 원래 정렬 순서를 지켜 빈자리를 위에서 아래로 채운다.
        var remaining = new List<Destination>(count);
        foreach (Destination item in baseOrder)
        {
            if (ReferenceEquals(item, active) || ReferenceEquals(item, bottom))
                continue;
            if (attention is not null && attention.Contains(item))
            {
                int attentionIndex = attentionItems.IndexOf(item);
                if (attentionIndex >= 0 && attentionIndex < placedAttention)
                    continue;
            }
            remaining.Add(item);
        }

        int remainingIndex = 0;
        for (int index = 0; index < anchor; index++)
        {
            if (result[index] is not null)
                continue;
            result[index] = remaining[remainingIndex++];
        }

        var ordered = new List<Destination>(count);
        foreach (Destination? item in result)
            ordered.Add(item!);
        return ordered;
    }
}
