using InputHack;
using Xunit;

namespace InputHack.Tests;

public class AwayDurationColorClassifierTests
{
    [Theory]
    [InlineData(0, AwayDurationColor.Neutral)]
    [InlineData(4, AwayDurationColor.Neutral)]
    [InlineData(5, AwayDurationColor.Yellow)]
    [InlineData(9, AwayDurationColor.Yellow)]
    [InlineData(10, AwayDurationColor.Orange)]
    [InlineData(29, AwayDurationColor.Orange)]
    [InlineData(30, AwayDurationColor.Red)]
    [InlineData(60, AwayDurationColor.Red)]
    public void Classify_UsesRequestedMinuteThresholds(int minutes, AwayDurationColor expected)
    {
        Assert.Equal(expected, AwayDurationColorClassifier.Classify(TimeSpan.FromMinutes(minutes)));
    }
}
