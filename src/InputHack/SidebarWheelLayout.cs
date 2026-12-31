namespace InputHack;

/// <summary>
/// 사이드바 "중앙 포커스 + 거리별 축소(휠)" 표시 계산.
/// WPF에 의존하지 않는 순수 함수 모음이라 단위 테스트로 검증한다.
/// </summary>
public static class SidebarWheelLayout
{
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

    /// <summary>
    /// 사이드바에 표시할 목적지 순서를 정한다.
    /// <list type="bullet">
    /// <item>Tab 전환 그룹(<paramref name="tabBase"/>)은 항상 제외 그룹(<paramref name="excludedBase"/>)보다
    /// 위에 온다(왼쪽 2px 세로 바가 그룹을 이어 보이게 한다).</item>
    /// <item>현재 탭(<paramref name="active"/>)이 속한 그룹은 active를 가운데 칸에 두고,
    /// 빨간 점이 켜진 항목(<paramref name="attention"/>)을 active에서 가까운 ±1, ±2… 자리부터
    /// 아래·위 번갈아 채운다. 나머지는 원래 정렬 순서(오래 안 본 순서·꺼진 것 아래)를 지켜
    /// 남은 자리를 위에서 아래로 채운다.</item>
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

        int center = count / 2;
        // 중심에서 가까운 자리부터: 아래(+1) → 위(-1) → 아래(+2) → 위(-2) …
        var slots = new List<int>(count - 1);
        for (int distance = 1; slots.Count < count - 1; distance++)
        {
            if (center + distance < count)
                slots.Add(center + distance);
            if (center - distance >= 0)
                slots.Add(center - distance);
        }

        var result = new Destination?[count];
        result[center] = active;

        int slotIndex = 0;
        var remaining = new List<Destination>(count - 1);
        foreach (Destination item in baseOrder)
        {
            if (ReferenceEquals(item, active))
                continue;
            if (attention is not null && attention.Contains(item))
            {
                if (slotIndex < slots.Count)
                {
                    result[slots[slotIndex++]] = item;
                    continue;
                }
            }
            remaining.Add(item);
        }

        int remainingIndex = 0;
        for (int i = 0; i < count; i++)
        {
            if (result[i] is not null)
                continue;
            result[i] = remaining[remainingIndex++];
        }

        var ordered = new List<Destination>(count);
        foreach (Destination? item in result)
            ordered.Add(item!);
        return ordered;
    }
}
