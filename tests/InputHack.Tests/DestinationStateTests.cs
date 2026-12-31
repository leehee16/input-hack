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
}
