using System.Text.Json;
using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class DestinationStateTests
{
    [Fact]
    public void InCycle_DefaultsToTrue_WhenMissingFromOldJson()
    {
        // 옛 destinations.json에는 InCycle(과거 InTabGroup) 필드가 없다 — 기본값 true로 읽혀야 한다.
        const string json = """
        {"Destinations":[{"Name":"옛 탭","Kind":"web","Url":"https://example.com/","InTabGroup":true}]}
        """;
        SavedState? state = JsonSerializer.Deserialize<SavedState>(json);
        Assert.NotNull(state);
        Destination destination = Assert.Single(state!.Destinations);
        Assert.True(destination.InCycle);
    }

    [Fact]
    public void InCycle_RoundTripsFalse()
    {
        var state = new SavedState();
        state.Destinations.Add(new Destination { Name = "빼 둔 탭", InCycle = false });
        state.Destinations.Add(new Destination { Name = "순환 탭" });

        string json = JsonSerializer.Serialize(state);
        SavedState? loaded = JsonSerializer.Deserialize<SavedState>(json);

        Assert.NotNull(loaded);
        Assert.False(loaded!.Destinations[0].InCycle);
        Assert.True(loaded.Destinations[1].InCycle);
    }

    [Fact]
    public void DetachAndAttach_PreservesTabSettingsAndUsage()
    {
        var tab = new Destination
        {
            Name = "기존 탭 이름",
            Kind = "web",
            Url = "https://example.com/",
            ViewedTimeTicks = 100,
            InCycle = false,
            FramePlacement = new FramePlacement(0.1, 0.2, 0.5, 0.6),
        };
        Guid tabId = tab.Id;
        string? previousContent = tab.GetContentId();

        tab.DetachContent();
        tab = JsonSerializer.Deserialize<Destination>(JsonSerializer.Serialize(tab))!;
        Assert.True(tab.IsEmpty);
        Assert.Null(tab.GetContentId());
        Assert.Empty(tab.Url);

        tab.AttachContent(new Destination { Name = "새 앱", ExePath = @"C:\Apps\app.exe" });
        Assert.Equal(tabId, tab.Id);
        Assert.Equal("기존 탭 이름", tab.DisplayName);
        Assert.Equal("새 앱", tab.Name);
        Assert.Equal(100, tab.ViewedTimeTicks);
        Assert.False(tab.InCycle);
        Assert.False(tab.IsEmpty);
        Assert.Equal(new FramePlacement(0.1, 0.2, 0.5, 0.6), tab.GetFramePlacement());
        Assert.NotEqual(previousContent, tab.GetContentId());
    }

    [Fact]
    public void ContentId_IdentifiesContentAcrossTabsAndDistinguishesRegisteredAppWindows()
    {
        var first = new Destination { ExePath = @"C:\Apps\app.exe", TitleKey = "Window 1" };
        var second = new Destination { ExePath = @"c:\apps\APP.exe", TitleKey = "window 1" };
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(first.GetContentId(), second.GetContentId());

        second.TitleKey = "Window 2";
        Assert.NotEqual(first.GetContentId(), second.GetContentId());
    }

    [Fact]
    public void ContentId_UsesNormalizedWebAddress()
    {
        var first = new Destination { Kind = "web", Url = "HTTPS://EXAMPLE.COM:443/work" };
        var second = new Destination { Kind = "web", Url = "https://example.com/work" };
        Assert.Equal(first.GetContentId(), second.GetContentId());

        second.Url = "https://example.com/inbox";
        Assert.NotEqual(first.GetContentId(), second.GetContentId());
    }

    [Fact]
    public void ExternalWindow_DefaultsToTheWindowTitleAndKeepsTheTabNameWhenReused()
    {
        var window = new OpenWindow(new IntPtr(1), "Warp 세션", @"C:\Apps\Warp.exe", 42);
        Destination tab = Destination.FromWindow(window);

        Assert.Equal("Warp 세션", tab.DisplayName);
        Assert.Equal("Warp 세션", tab.Name);
        Assert.Equal("Warp 세션", tab.WindowTitle);
        tab.CustomName = "작업 터미널";
        Assert.Equal("작업 터미널", tab.DisplayName);
        tab.CustomName = null;

        tab.DetachContent();
        tab.AttachContent(new Destination { Kind = "web", Name = "사이트", Url = "https://example.com/" });
        Assert.Equal("Warp 세션", tab.DisplayName);
        Assert.Equal("사이트", tab.Name);
    }

    [Fact]
    public void MissingPlacementAndSessionIds_LoadLegacyData()
    {
        const string json = """
        {"Destinations":[{"FrameScalePercent":70}],"UsageLog":[{"DestinationName":"기존 탭"}]}
        """;
        var state = JsonSerializer.Deserialize<SavedState>(json)!;
        var placement = Assert.Single(state.Destinations).GetFramePlacement();
        Assert.Equal(0.15, placement.Left, 8);
        Assert.Equal(0.7, placement.Width, 8);
        var session = Assert.Single(state.UsageLog);
        Assert.Equal("기존 탭", session.DestinationName);
        Assert.Null(session.DestinationId);
        Assert.Null(session.ContentId);
        Assert.Empty(state.NoteLog);
    }

    [Fact]
    public void FrameResize_ChangesTwoDimensionsIndependentlyWithinTheFrame()
    {
        var placement = new FramePlacement(0.3, 0.2, 0.5, 0.5);
        Assert.Equal(new FramePlacement(0.3, 0.2, 0.12, 0.8), placement.Resize(0, 1));
    }

    [Fact]
    public void Split_ProducesEqualNonOverlappingLeftAndRightAreas()
    {
        var (left, right) = FramePlacement.SplitHorizontally(0.1);
        Assert.Equal(left.Width, right.Width);
        Assert.Equal(1, left.Height);
        Assert.Equal(1, right.Height);
        Assert.True(left.IsValid && right.IsValid);
        Assert.Equal(0.1, right.Left - (left.Left + left.Width), 8);
        Assert.Equal(1, right.Left + right.Width, 8);
    }

    [Fact]
    public void SecondWindow_SurvivesReloadAndClearsWhenTheTabIsEmptied()
    {
        var tab = new Destination { Name = "왼쪽", SecondWindow = new Destination { Name = "오른쪽", ExePath = "app.exe" } };
        var restored = JsonSerializer.Deserialize<Destination>(JsonSerializer.Serialize(tab))!;
        Assert.Equal("오른쪽", restored.SecondWindow?.Name);
        restored.DetachContent();
        Assert.True(restored.IsEmpty);
        Assert.Null(restored.SecondWindow);
    }

    [Fact]
    public void Preview_ReusesTheSelectedPaneAcrossReloadButNotAfterItsContentChanges()
    {
        var tab = new Destination
        {
            Kind = "web",
            Url = "https://example.com/",
            SecondWindow = new Destination { Name = "Companion", ExePath = "companion.exe" },
        };
        tab.Preview = new WindowPreview(tab.SecondWindow.Id, tab.SecondWindow.GetContentId()!,
            new FramePlacement(0.1, 0.2, 0.5, 0.6));
        var restored = JsonSerializer.Deserialize<Destination>(JsonSerializer.Serialize(tab))!;
        Assert.Same(restored.SecondWindow, restored.GetPreviewSource());

        restored.SecondWindow!.ExePath = "unrelated.exe";
        Assert.Null(restored.GetPreviewSource());
    }

    [Fact]
    public void NoteLog_RecordsChangesAndClearingAndSurvivesTabDeletion()
    {
        var tab = new Destination { Name = "기존", Kind = "web", Url = "https://example.com/" };
        var state = new SavedState { Destinations = [tab] };
        DateTimeOffset edited = new(2027, 1, 2, 0, 0, 0, TimeSpan.Zero);

        Assert.True(state.UpdateNote(tab, "한 줄\n두 줄", edited));
        Assert.False(state.UpdateNote(tab, "한 줄\n두 줄", edited.AddSeconds(1)));
        tab.DetachContent();
        Assert.Equal("한 줄\n두 줄", tab.Note);
        Assert.True(state.UpdateNote(tab, "", edited.AddMinutes(1)));
        Assert.Null(tab.Note);
        state.Destinations.Remove(tab);

        SavedState restored = JsonSerializer.Deserialize<SavedState>(JsonSerializer.Serialize(state))!;
        Assert.Empty(restored.Destinations);
        Assert.Collection(restored.NoteLog,
            entry =>
            {
                Assert.Equal(tab.Id, entry.DestinationId);
                Assert.Equal("기존", entry.DestinationName);
                Assert.NotNull(entry.ContentId);
                Assert.Equal(edited, entry.ChangedAt);
                Assert.Equal("한 줄\n두 줄", entry.Text);
            },
            entry =>
            {
                Assert.Null(entry.ContentId);
                Assert.Null(entry.Text);
            });
    }
}
