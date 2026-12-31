namespace InputHack;

/// <summary>
/// 목적지 전환 순환 계산. 다음/이전 단축키가 쓰는 규칙을 순수 함수로 둔다.
/// 모든 목적지가 한 목록이므로, 실행 중인 목적지의 화면 표시 순서를 그대로 순환한다.
/// </summary>
public static class DestinationCycle
{
    /// <summary>
    /// <paramref name="selected"/>에서 <paramref name="direction"/> 방향(+1 다음, -1 이전)으로 이동할
    /// 목적지를 돌려준다. 목록이 비어 있으면 null. 선택된 목적지가 목록에 없으면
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
