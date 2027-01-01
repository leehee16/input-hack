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
}
