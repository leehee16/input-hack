using System.Runtime.InteropServices;
using System.Windows;

namespace InputHack;

internal static class WebDestinationRegistration
{
    public static Destination? FromUrl(string? text)
    {
        text = text?.Trim();
        if (text is null ||
            (!text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
             !text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) ||
            !Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(uri.Host))
            return null;

        return new Destination { Kind = "web", Name = uri.Host, Url = uri.AbsoluteUri };
    }

    public static Destination? FromClipboard()
    {
        try
        {
            return FromUrl(Clipboard.GetText());
        }
        catch (ExternalException)
        {
            return null;
        }
    }
}
