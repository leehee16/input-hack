namespace InputHack;

/// <summary>
/// 목적지 전환 계산. 다음/이전 단축키가 쓰는 규칙을 순수 함수로 둔다.
/// 사이드바에서 현재 탭은 항상 목록 맨 아래에 놓이므로 화면 순서로 한 칸씩 옮기면
/// 맨 아래(현재) ↔ 맨 위(방금 본 탭) 두 탭만 핑퐁하게 된다.
/// 그래서 화면 순서가 아니라 "얼마나 오래 안 봤는지(LastViewed)"로 대상을 고른다.
/// </summary>
public static class DestinationCycle
{
    /// <summary>
    /// 실행 중인 <paramref name="targets"/> 중 순환 대상(<see cref="Destination.InCycle"/> == true)이고
    /// 현재 선택된 탭(<paramref name="selected"/>)이 아닌 목적지 하나를 고른다.
    /// 순환에서 뺀(InCycle == false) 탭은 후보에서 제외하므로, 그 탭을 보고 있다가 다음/이전을 눌러도
    /// 순환 대상 중 가장 오래 안 본/방금 보던 탭으로 이동한다.
    /// <list type="bullet">
    /// <item><paramref name="direction"/> &gt; 0(다음): <paramref name="lastViewed"/>가 가장 작은
    /// (가장 오래 안 본) 탭. 네 탭 [A, B, C, D](최신 → 오래됨)에서 다음을 반복하면 D → C → B → A →
    /// D … 로 전체를 한 바퀴 순환한다.</item>
    /// <item><paramref name="direction"/> &lt; 0(이전): <paramref name="lastViewed"/>가 가장 큰
    /// (방금 보던) 탭. Alt+Tab으로 직전 창으로 돌아가는 것과 같다.</item>
    /// </list>
    /// <paramref name="lastViewed"/>에 기록이 없는 탭은 <see cref="long.MinValue"/>(가장 오래된 것)로 본다.
    /// 값이 같으면 <paramref name="targets"/>에서 먼저 나온 탭을 고른다.
    /// 나머지 후보가 없으면(실행 중인 탭이 없거나 현재 탭뿐이면) null.
    /// </summary>
    public static Destination? NextTarget(
        IReadOnlyList<Destination> targets,
        Destination? selected,
        int direction,
        IReadOnlyDictionary<Destination, long>? lastViewed)
    {
        bool forward = direction > 0;
        Destination? pick = null;
        long pickViewed = 0;
        foreach (Destination candidate in targets)
        {
            if (ReferenceEquals(candidate, selected) || !candidate.InCycle)
                continue;
            long viewed = lastViewed is not null && lastViewed.TryGetValue(candidate, out long value)
                ? value
                : long.MinValue;
            if (pick is null || (forward ? viewed < pickViewed : viewed > pickViewed))
            {
                pick = candidate;
                pickViewed = viewed;
            }
        }
        return pick;
    }
}
