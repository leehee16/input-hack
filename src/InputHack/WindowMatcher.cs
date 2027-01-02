namespace InputHack;

/// <summary>열린 최상위 앱 창의 식별 정보.</summary>
public sealed record OpenWindow(IntPtr Handle, string Title, string ExePath, uint ProcessId);

internal static class WindowMatcher
{
    private static readonly string[] TitleSuffixes =
    {
        "Google Chrome", "Microsoft Edge", "Mozilla Firefox", "Brave", "Arc",
        "Opera", "Vivaldi", "Whale", "Chromium",
    };

    private static readonly string[] TitleSeparators = { " - ", " — ", " – ", " | ", " · " };

    internal static string ExtractTitleKey(string title)
    {
        string trimmed = title.Trim();
        string[] parts = trimmed.Split(TitleSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length <= 1)
            return trimmed;
        // 브라우저 이름을 빼고 남은 마지막 부분을 사이트 이름으로 사용한다.
        return TitleSuffixes.Contains(parts[^1], StringComparer.OrdinalIgnoreCase) ? parts[^2] : parts[^1];
    }

    internal static Dictionary<Destination, OpenWindow> MatchUnbound(
        IEnumerable<Destination> destinations, IReadOnlyList<OpenWindow> windows, IEnumerable<IntPtr> occupiedHandles)
    {
        var occupied = occupiedHandles.ToHashSet();
        var proposals = new List<(Destination Destination, OpenWindow Window, int Priority)>();
        foreach (Destination destination in destinations)
        {
            OpenWindow[] sameExe = windows.Where(window => UsesExecutable(destination, window)).ToArray();
            OpenWindow[] exact = sameExe.Where(window =>
                string.Equals(window.Title, destination.WindowTitle, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (exact.Length > 0)
            {
                AddUniqueProposal(destination, exact, priority: 0);
                continue;
            }

            string key = string.IsNullOrWhiteSpace(destination.TitleKey)
                ? ExtractTitleKey(destination.WindowTitle ?? "")
                : destination.TitleKey;
            OpenWindow[] hinted = key.Length == 0 ? [] : sameExe.Where(window =>
                window.Title.Contains(key, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (hinted.Length > 0)
            {
                AddUniqueProposal(destination, hinted, priority: 1);
            }
            else if (sameExe.Length == 1)
            {
                AddUniqueProposal(destination, sameExe, priority: 2);
            }
        }

        var contestedExecutableFallbacks = proposals.Where(proposal => proposal.Priority == 2)
            .GroupBy(proposal => proposal.Window.Handle)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet();
        var matches = new Dictionary<Destination, OpenWindow>();
        foreach (var proposal in proposals.OrderBy(proposal => proposal.Priority))
        {
            if (proposal.Priority == 2 && contestedExecutableFallbacks.Contains(proposal.Window.Handle))
                continue;
            if (occupied.Add(proposal.Window.Handle))
                matches.Add(proposal.Destination, proposal.Window);
        }
        return matches;

        void AddUniqueProposal(Destination destination, IEnumerable<OpenWindow> candidates, int priority)
        {
            OpenWindow[] available = candidates.Where(window => !occupied.Contains(window.Handle)).Take(2).ToArray();
            if (available.Length == 1)
                proposals.Add((destination, available[0], priority));
        }
    }

    internal static bool UsesExecutable(Destination destination, OpenWindow window) =>
        !string.IsNullOrWhiteSpace(destination.ExePath) &&
        string.Equals(destination.ExePath, window.ExePath, StringComparison.OrdinalIgnoreCase);

    internal static Dictionary<Destination, OpenWindow> MatchExactTitles(IEnumerable<Destination> destinations,
        IReadOnlyList<OpenWindow> windows, IEnumerable<IntPtr> occupiedHandles)
    {
        var occupied = occupiedHandles.ToHashSet();
        var matches = new Dictionary<Destination, OpenWindow>();
        foreach (Destination destination in destinations)
        {
            var candidates = windows.Where(window => !occupied.Contains(window.Handle) &&
                UsesExecutable(destination, window) &&
                string.Equals(window.Title, destination.WindowTitle, StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray();
            if (candidates.Length == 1)
            {
                matches.Add(destination, candidates[0]);
                occupied.Add(candidates[0].Handle);
            }
        }
        return matches;
    }
}
