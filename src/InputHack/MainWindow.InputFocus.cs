using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace InputHack;

public partial class MainWindow
{
    private async Task FocusDestinationInputAsync(Destination destination, int version)
    {
        if (destination.IsWeb)
        {
            if (!_webViews.TryGetValue(destination, out var webView) || webView.CoreWebView2 is not { } browser)
                return;

            try
            {
                await browser.ExecuteScriptAsync("""
                    (() => {
                      if (!document.hasFocus()) return;
                      const selector = 'textarea, [contenteditable="true"], [contenteditable="plaintext-only"], input:not([type]), input[type="text"], input[type="search"], input[type="email"], input[type="url"], input[type="tel"]';
                      const current = document.activeElement;
                      if (current?.matches(selector) || current?.tagName === 'IFRAME') return;
                      const candidates = [...document.querySelectorAll(selector)].filter(el =>
                        !el.matches(':disabled, [readonly]') &&
                        el.getClientRects().length > 0 &&
                        getComputedStyle(el).visibility === 'visible' &&
                        !el.closest('[inert], [aria-hidden="true"]'));
                      const editor = candidates.find(el => el.matches('textarea, [contenteditable]'));
                      (editor ?? candidates[0])?.focus();
                    })();
                    """);
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                // Navigation or tab disposal can invalidate the script request.
            }
            return;
        }

        IntPtr handle = _activeAppHandle;
        if (handle == IntPtr.Zero)
            return;

        await Task.Run(() =>
        {
            if (Volatile.Read(ref _activationVersion) != version || NativeMethods.GetForegroundWindow() != handle)
                return;

            try
            {
                AutomationElement? focused = AutomationElement.FocusedElement;
                ControlType? type = focused?.Current.ControlType;
                if (type == ControlType.Edit || type == ControlType.Document)
                    return;

                AutomationElement window = AutomationElement.FromHandle(handle);
                var edit = new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                    new PropertyCondition(AutomationElement.IsEnabledProperty, true),
                    new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
                    new PropertyCondition(AutomationElement.IsKeyboardFocusableProperty, true),
                    new PropertyCondition(AutomationElement.IsPasswordProperty, false));
                AutomationElement? document = window.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));

                // In a browser, avoid moving focus to the address bar.
                foreach (AutomationElement element in (document ?? window).FindAll(TreeScope.Descendants, edit))
                {
                    if (element.TryGetCurrentPattern(ValuePattern.Pattern, out object value) &&
                        ((ValuePattern)value).Current.IsReadOnly)
                        continue;

                    if (Volatile.Read(ref _activationVersion) == version && NativeMethods.GetForegroundWindow() == handle)
                        element.SetFocus();
                    break;
                }
            }
            catch (Exception ex) when (ex is COMException or ElementNotAvailableException or
                                       InvalidOperationException or UnauthorizedAccessException)
            {
                // Some external applications do not expose a focusable input control.
            }
        });
    }
}
