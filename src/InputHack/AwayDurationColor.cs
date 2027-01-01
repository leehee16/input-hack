namespace InputHack;

public enum AwayDurationColor
{
    Neutral,
    Yellow,
    Orange,
    Red
}

public static class AwayDurationColorClassifier
{
    public static AwayDurationColor Classify(TimeSpan away)
    {
        if (away >= TimeSpan.FromMinutes(30))
            return AwayDurationColor.Red;
        if (away >= TimeSpan.FromMinutes(10))
            return AwayDurationColor.Orange;
        if (away >= TimeSpan.FromMinutes(5))
            return AwayDurationColor.Yellow;
        return AwayDurationColor.Neutral;
    }
}
