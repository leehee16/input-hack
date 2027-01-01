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

    private static OpenWindow Window(int handle, string title) => new(new IntPtr(handle), title, TerminalPath, 42);
}
