using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class UpdateIndicatorTests
{
    [Theory]
    [InlineData("0.4.5", "0.4.5")]
    [InlineData("0.4.5.0", "0.4.5")]
    [InlineData("v0.4.5", "0.4.5")]
    [InlineData("V0.5.0", "0.5.0")]
    [InlineData(" 0.5.0 ", "0.5.0")]
    [InlineData("0.5.0.1", "0.5.0.1")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void FormatVersion_ShortensVersionText(string? input, string expected)
    {
        Assert.Equal(expected, UpdateIndicator.FormatVersion(input));
    }

    [Fact]
    public void Available_ShowsArrowBetweenVersions()
    {
        Assert.Equal("0.4.5 → 0.5.0", UpdateIndicator.Available("0.4.5", "0.5.0"));
        Assert.Equal("0.4.5 → 0.5.0", UpdateIndicator.Available("0.4.5.0", "0.5.0.0"));
    }

    [Fact]
    public void Progress_AppendsPercent()
    {
        Assert.Equal("0.4.5 → 0.5.0 · 42%", UpdateIndicator.Progress("0.4.5", "0.5.0", 42));
        Assert.Equal("0.4.5 → 0.5.0 · 0%", UpdateIndicator.Progress("0.4.5", "0.5.0", -5));
        Assert.Equal("0.4.5 → 0.5.0 · 100%", UpdateIndicator.Progress("0.4.5", "0.5.0", 150));
    }

    [Fact]
    public void UpToDate_ShowsShortLatestText()
    {
        Assert.Equal("최신 v0.5.0", UpdateIndicator.UpToDate("0.5.0"));
        Assert.Equal("최신 v0.5.0", UpdateIndicator.UpToDate("0.5.0.0"));
    }
}
