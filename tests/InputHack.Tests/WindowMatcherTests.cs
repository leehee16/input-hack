using Xunit;

namespace InputHack.Tests;

public sealed class WindowMatcherTests
{
    private const string TerminalPath = @"C:\Apps\WindowsTerminal.exe";

    [Fact]
    public void MatchUnbound_ReservesEachWindowForOneDestination()
    {
        var first = new Destination { ExePath = TerminalPath, WindowTitle = "서버 로그" };
        var second = new Destination { ExePath = TerminalPath, WindowTitle = "개발 콘솔" };
        var duplicate = new Destination { ExePath = TerminalPath, WindowTitle = "서버 로그" };
        OpenWindow logs = Window(1, "서버 로그");
        OpenWindow console = Window(2, "개발 콘솔");

        var matches = WindowMatcher.MatchUnbound([first, second, duplicate], [console, logs], []);

        Assert.Equal(logs, matches[first]);
        Assert.Equal(console, matches[second]);
        Assert.False(matches.ContainsKey(duplicate));
    }

    [Fact]
    public void MatchUnbound_PrefersExactTitleOverEarlierKeyword()
    {
        var keyword = new Destination { ExePath = TerminalPath, TitleKey = "console" };
        var exact = new Destination { ExePath = TerminalPath.ToUpperInvariant(), WindowTitle = "DEV CONSOLE" };
        OpenWindow window = Window(1, "dev console");

        var matches = WindowMatcher.MatchUnbound([keyword, exact], [window], []);

        Assert.Equal(window, matches[exact]);
        Assert.False(matches.ContainsKey(keyword));
    }

    [Fact]
    public void MatchUnbound_SkipsReservedWindowAndMatchesUnoccupiedHint()
    {
        var destination = new Destination { ExePath = TerminalPath, TitleKey = "console" };
        OpenWindow occupied = Window(1, "work console");
        OpenWindow available = Window(2, "dev console");

        var matches = WindowMatcher.MatchUnbound([destination], [occupied, available], [occupied.Handle]);

        Assert.Equal(available, matches[destination]);
    }

    [Fact]
    public void MatchUnbound_LeavesUnknownOrAmbiguousSessionsUnconnected()
    {
        var unknown = new Destination { ExePath = TerminalPath, WindowTitle = "서버 로그" };
        var ambiguous = new Destination { ExePath = TerminalPath, TitleKey = "console" };
        var exeOnly = new Destination { ExePath = TerminalPath };

        var matches = WindowMatcher.MatchUnbound([unknown, ambiguous, exeOnly],
            [Window(1, "work console"), Window(2, "dev console")], []);

        Assert.Empty(matches);
    }

    [Fact]
    public void MatchUnbound_UsesSingleExecutableMatchForRegistrationWithoutTitle()
    {
        var destination = new Destination { ExePath = TerminalPath };
        OpenWindow window = Window(1, "dev console");

        Assert.Equal(window, WindowMatcher.MatchUnbound([destination], [window], [])[destination]);
        Assert.Empty(WindowMatcher.MatchUnbound([destination], [window], [window.Handle]));
    }

    [Fact]
    public void MatchUnbound_ReusesSingleExecutableWindowWhenSessionTitleChanges()
    {
        var destination = new Destination { ExePath = TerminalPath, WindowTitle = "old session", TitleKey = "old session" };
        OpenWindow newSession = Window(1, "new session");
        var otherApp = new OpenWindow(new IntPtr(2), "old session", @"D:\Other\WindowsTerminal.exe", 43);

        var matches = WindowMatcher.MatchUnbound([destination], [newSession, otherApp], []);

        Assert.Equal(newSession, matches[destination]);
    }

    [Fact]
    public void MatchUnbound_ReservesSingleExecutableWindowForBetterTitleMatch()
    {
        var renamed = new Destination { ExePath = TerminalPath, WindowTitle = "old session" };
        var exact = new Destination { ExePath = TerminalPath, WindowTitle = "current session" };
        OpenWindow window = Window(1, "current session");

        var matches = WindowMatcher.MatchUnbound([renamed, exact], [window], []);

        Assert.Equal(window, matches[exact]);
        Assert.False(matches.ContainsKey(renamed));
    }

    [Fact]
    public void MatchUnbound_LeavesSingleExecutableWindowAvailableWhenSeveralStaleTabsCouldUseIt()
    {
        var first = new Destination { ExePath = TerminalPath, WindowTitle = "old session 1" };
        var second = new Destination { ExePath = TerminalPath, WindowTitle = "old session 2" };
        OpenWindow window = Window(1, "current session");

        Assert.Empty(WindowMatcher.MatchUnbound([first, second], [window], []));
    }

    [Fact]
    public void MatchExactTitles_DoesNotReplaceAClosedSecondWindowWithAnUnrelatedSession()
    {
        var second = new Destination { ExePath = TerminalPath, WindowTitle = "registered companion" };
        OpenWindow other = Window(1, "unrelated session");
        OpenWindow exact = Window(2, "registered companion");

        Assert.Empty(WindowMatcher.MatchExactTitles([second], [other], []));
        Assert.Empty(WindowMatcher.MatchExactTitles([second], [other, exact], [exact.Handle]));
        Assert.Equal(exact, WindowMatcher.MatchExactTitles([second], [other, exact], [])[second]);
    }

    private static OpenWindow Window(int handle, string title) => new(new IntPtr(handle), title, TerminalPath, 42);
}
