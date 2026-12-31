namespace InputHack;

/// <summary>
/// 목적지 전환 순환 계산. 다음/이전 단축키와 Tab 강제 키가 같은 규칙을 쓰도록 순수 함수로 둔다.
/// 제외 그룹(<see cref="Destination.InTabGroup"/> == false)의 목적지는 순환 대상에 넣지 않는다.
/// </summary>
public static class DestinationCycle
{
    /// <summary>화면 표시 순서에서 Tab 전환 그룹(<see cref="Destination.InTabGroup"/>)에 있는 목적지만 골라 순환 목록을 만든다.</summary>
    public static List<Destination> TabGroupTargets(IEnumerable<Destination> runningInDisplayOrder) =>
        runningInDisplayOrder.Where(destination => destination.InTabGroup).ToList();

    /// <summary>
    /// <paramref name="selected"/>에서 <paramref name="direction"/> 방향(+1 다음, -1 이전)으로 이동할
    /// 목적지를 돌려준다. 목록이 비어 있으면 null. 선택된 목적지가 목록에 없으면(제외 그룹을 보고 있는 경우 등)
    /// direction이 양수면 첫 항목, 음수면 마지막 항목으로 간다.
    /// </summary>
    public static Destination? NextTarget(IReadOnlyList<Destination> targets, Destination? selected, int direction)
    {
        int count = targets.Count;
        if (count == 0)
            return null;
        int current = -1;
        for (int index = 0; index < count; index++)
        {
            if (ReferenceEquals(targets[index], selected))
            {
                current = index;
                break;
            }
        }
        int step = direction < 0 ? -1 : 1;
        int next = current < 0
            ? (step > 0 ? 0 : count - 1)
            : (current + step + count) % count;
        return targets[next];
    }
}
