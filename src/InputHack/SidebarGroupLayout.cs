namespace InputHack;

internal enum SidebarGroup
{
    Top,
    Middle,
    Bottom,
}

public static class SidebarGroupLayout
{
    /// <summary>각 그룹의 수동 순서를 유지하며 순환 대상 그룹을 위쪽에 둔다.</summary>
    public static List<Destination> Order(IEnumerable<Destination> destinations) =>
        destinations.OrderBy(GroupOf).ToList();

    internal static SidebarGroup GroupOf(Destination destination) => destination.InCycle
        ? SidebarGroup.Top
        : destination.InBottomGroup ? SidebarGroup.Bottom : SidebarGroup.Middle;

    internal static bool Move(List<Destination> destinations, Destination source, SidebarGroup group,
        Destination? anchor, bool after)
    {
        int from = destinations.IndexOf(source);
        int anchorIndex = anchor is null ? -1 : destinations.IndexOf(anchor);
        if (from < 0 || (anchor is not null && (anchorIndex < 0 || source == anchor || GroupOf(anchor) != group)))
            return false;

        int to = anchor is null ? destinations.Count : anchorIndex + (after ? 1 : 0);
        if (from < to)
            to--;
        if (from == to && GroupOf(source) == group)
            return false;

        destinations.RemoveAt(from);
        source.InCycle = group == SidebarGroup.Top;
        source.InBottomGroup = group == SidebarGroup.Bottom;
        destinations.Insert(to, source);
        return true;
    }
}
