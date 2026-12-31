using Xunit;

namespace InputHack.Tests;

public class WebUnreadBadgeTests
{
    [Theory]
    [InlineData("(3) Inbox", 3)]
    [InlineData(" [99+] Chat", 99)]
    [InlineData("(0) Inbox", 0)]
    [InlineData("Sprint (4)", 0)]
    [InlineData("(12px) Reference", 0)]
    [InlineData("(2026)Calendar", 0)]
    [InlineData("(999999999999) Inbox", 0)]
    public void Read_RecognizesOnlyBoundedTitlePrefixes(string title, int expected) =>
        Assert.Equal(expected, WebUnreadBadge.Read(title));
}
