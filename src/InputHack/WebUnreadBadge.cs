using System.Globalization;
using System.Text.RegularExpressions;

namespace InputHack;

internal static partial class WebUnreadBadge
{
    // Read only badges at the start of a title, such as "(3) Inbox" or "[9+] Chat".
    [GeneratedRegex(@"^\s*(?:\(([0-9]{1,9})\+?\)|\[([0-9]{1,9})\+?\])\s")]
    private static partial Regex TitlePrefix();

    internal static int Read(string title)
    {
        Match match = TitlePrefix().Match(title);
        if (!match.Success)
            return 0;

        Group count = match.Groups[1].Success ? match.Groups[1] : match.Groups[2];
        return int.Parse(count.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
    }
}
