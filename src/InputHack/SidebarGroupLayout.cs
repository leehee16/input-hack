namespace InputHack;

public static class SidebarGroupLayout
{
    /// <summary>각 그룹의 수동 순서를 유지하며 순환 대상 그룹을 위쪽에 둔다.</summary>
    public static List<Destination> Order(IEnumerable<Destination> destinations)
    {
        var included = new List<Destination>();
        var excluded = new List<Destination>();
        foreach (Destination destination in destinations)
        {
            if (destination.InCycle)
                included.Add(destination);
            else
                excluded.Add(destination);
        }
        included.AddRange(excluded);
        return included;
    }

    /// <summary>두 그룹이 모두 있을 때만 구분선 위치를 돌려준다.</summary>
    public static int SeparatorIndex(IReadOnlyList<Destination> ordered)
    {
        for (int index = 0; index < ordered.Count; index++)
        {
            if (!ordered[index].InCycle)
                return index > 0 ? index : -1;
        }
        return -1;
    }

    internal static bool Move(List<Destination> destinations, Destination source, bool inCycle,
        Destination? anchor, bool after)
    {
        int from = destinations.IndexOf(source);
        int anchorIndex = anchor is null ? -1 : destinations.IndexOf(anchor);
        if (from < 0 || (anchor is not null && (anchorIndex < 0 || source == anchor || anchor.InCycle != inCycle)))
            return false;

        int to = anchor is null ? destinations.Count : anchorIndex + (after ? 1 : 0);
        if (from < to)
            to--;
        if (from == to && source.InCycle == inCycle)
            return false;

        destinations.RemoveAt(from);
        source.InCycle = inCycle;
        destinations.Insert(to, source);
        return true;
    }
}
