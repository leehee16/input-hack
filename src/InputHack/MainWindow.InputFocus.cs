using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Threading;

namespace InputHack;

public partial class MainWindow
{
    private const string WebInputMemoryScript = """
        (() => {
          const selector = 'textarea, [contenteditable="true"], [contenteditable="plaintext-only"], input:not([type]), input[type="text"], input[type="search"], input[type="email"], input[type="url"], input[type="tel"]';
          const canFocus = el => el?.matches(selector) && el.isConnected &&
            !el.matches(':disabled, [readonly]') && el.getClientRects().length > 0 &&
            getComputedStyle(el).visibility === 'visible' && !el.closest('[inert], [aria-hidden="true"]');
          let lastInput;
          document.addEventListener('focusin', event => {
            const editor = event.target.closest?.(selector);
            if (canFocus(editor)) lastInput = editor;
          }, true);

          const editorFields = 'textarea, input:not([type]), input[type=text], input[type=search], input[type=email], input[type=url], input[type=tel], input[type=password], input[type=number], input[type=date], input[type=time], input[type=month], input[type=week], input[type=datetime-local]';
          let composing = false;
          document.addEventListener('compositionstart', () => { composing = true; }, true);
          document.addEventListener('compositionend', () => { composing = false; }, true);
          window.addEventListener('blur', () => { composing = false; });

          window[Symbol.for('InputHack.focusEditor')] = () => {
            if (!document.hasFocus()) return false;
            if (composing) return true;
            let current = document.activeElement;
            while (current?.shadowRoot?.activeElement) current = current.shadowRoot.activeElement;
            if (current?.isContentEditable || current?.matches(editorFields) || current?.tagName === 'IFRAME') return true;
            if (canFocus(lastInput)) {
              lastInput.focus({ preventScroll: true });
              return true;
            }
            const inputs = [...document.querySelectorAll(selector)].filter(canFocus);
            const editor = inputs.find(el => el.matches('textarea, [contenteditable]'));
            (editor ?? inputs[0])?.focus({ preventScroll: true });
            return true;
          };
        })();
        """;

    private sealed record AppInput(IntPtr Child, AutomationElement? Editor);
    private readonly Dictionary<IntPtr, AppInput> _lastAppInput = new();

    private void ForgetAppInput(IntPtr handle) => _lastAppInput.Remove(handle);

    private async Task RememberAppInputAsync(int version)
    {
        IntPtr handle = _activeAppHandle;
        if (handle == IntPtr.Zero)
            return;

        uint thread = NativeMethods.GetWindowThreadProcessId(handle, out uint pid);
        var info = new NativeMethods.GUITHREADINFO { Size = Marshal.SizeOf<NativeMethods.GUITHREADINFO>() };
        _lastAppInput.TryGetValue(handle, out var previous);
        IntPtr child = thread != 0 && NativeMethods.GetGUIThreadInfo(thread, ref info) &&
            NativeMethods.IsChild(handle, info.Focus) ? info.Focus : previous?.Child ?? IntPtr.Zero;
        AutomationElement? editor = previous?.Editor;
        if (NativeMethods.GetForegroundWindow() == handle)
        {
            try
            {
                AutomationElement? focused = await Task.Run(() => ReadFocusedEditor(handle, pid))
                    .WaitAsync(TimeSpan.FromMilliseconds(90));
                editor = focused ?? editor;
            }
            catch (TimeoutException)
            {
                // A slow accessibility provider must not stall switching.
            }
        }

        if (!_closed && _activationVersion == version && _activeAppHandle == handle)
            _lastAppInput[handle] = new AppInput(child, editor);
    }

    private static AutomationElement? ReadFocusedEditor(IntPtr handle, uint pid)
    {
        try
        {
            if (NativeMethods.GetForegroundWindow() != handle)
                return null;
            AutomationElement? input = AutomationElement.FocusedElement;
            return input is not null && input.Current.ProcessId == pid &&
                IsEditable(input) && NativeMethods.GetForegroundWindow() == handle ? input : null;
        }
        catch (Exception ex) when (IsAutomationFailure(ex))
        {
            return null;
        }
    }

    private static bool IsShellHandoff(IntPtr foreground) =>
        foreground == IntPtr.Zero || foreground == NativeMethods.GetShellWindow();

    private void BringDestinationToForeground(IntPtr target)
    {
        IntPtr foreground = NativeMethods.GetForegroundWindow();
        if (foreground == target)
            return;

        if (NativeMethods.SetForegroundWindow(target) || foreground == IntPtr.Zero ||
            (foreground != OwnHandle && foreground != _activeAppHandle))
            return;

        uint thread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        RunWithInputQueue(thread, () => NativeMethods.SetForegroundWindow(target));
    }

    private static void RunWithInputQueue(uint thread, Action action)
    {
        if (thread == 0)
            return;
        uint localThread = NativeMethods.GetCurrentThreadId();
        if (thread == localThread)
        {
            action();
            return;
        }
        if (!NativeMethods.AttachThreadInput(localThread, thread, true))
            return;
        try
        {
            action();
        }
        finally
        {
            NativeMethods.AttachThreadInput(localThread, thread, false);
        }
    }

    private async Task FocusDestinationInputAsync(Destination destination, int version)
    {
        IntPtr target = destination.IsWeb ? OwnHandle : _activeAppHandle;
        if (target == IntPtr.Zero)
            return;

        // Win32 may complete a foreground switch on another thread.
        for (int attempt = 0; attempt < 3 && NativeMethods.GetForegroundWindow() != target; attempt++)
        {
            await Task.Delay(35);
            if (!IsCurrentActivation(destination, version) || _active != destination)
                return;
            IntPtr foreground = NativeMethods.GetForegroundWindow();
            if (foreground != OwnHandle && foreground != target && !IsShellHandoff(foreground))
                return;
            BringDestinationToForeground(target);
        }
        if (NativeMethods.GetForegroundWindow() != target)
            return;

        if (destination.IsWeb)
        {
            // Wait for the hosted HWND to be shown before handing it keyboard focus.
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            if (!IsCurrentActivation(destination, version) || _active != destination ||
                NativeMethods.GetForegroundWindow() != target)
                return;
            if (!_webViews.TryGetValue(destination, out var webView) || GetWebCore(webView) is not { } browser)
                return;
            if (!webView.IsKeyboardFocusWithin)
                webView.Focus();
            try
            {
                const string restoreEditor = "window[Symbol.for('InputHack.focusEditor')]?.()";
                string result = await browser.ExecuteScriptAsync(restoreEditor);
                if (result == "false")
                {
                    // Chromium can receive native focus just after the first script runs.
                    await Task.Delay(35);
                    if (IsCurrentActivation(destination, version) && _active == destination &&
                        IsCurrentWebView(destination, webView) && webView.IsKeyboardFocusWithin &&
                        NativeMethods.GetForegroundWindow() == target)
                        await browser.ExecuteScriptAsync(restoreEditor);
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                // Navigation or tab disposal can invalidate the script request.
            }
            return;
        }

        _lastAppInput.TryGetValue(target, out var previous);
        if (previous is { Child: var child } && NativeMethods.IsChild(target, child))
        {
            uint thread = NativeMethods.GetWindowThreadProcessId(child, out _);
            var info = new NativeMethods.GUITHREADINFO { Size = Marshal.SizeOf<NativeMethods.GUITHREADINFO>() };
            if (thread != 0 && NativeMethods.GetGUIThreadInfo(thread, ref info) && info.Focus != child)
                RunWithInputQueue(thread, () => NativeMethods.SetFocus(child));
        }

        try
        {
            await Task.Run(() => FocusNativeEditor(target, version, previous?.Editor))
                .WaitAsync(TimeSpan.FromMilliseconds(250));
        }
        catch (TimeoutException)
        {
            // Leave the active window usable if its accessibility provider is slow.
        }
    }

    private void FocusNativeEditor(IntPtr handle, int version, AutomationElement? previous)
    {
        bool StillActive() => Volatile.Read(ref _activationVersion) == version &&
            NativeMethods.GetForegroundWindow() == handle;
        if (!StillActive())
            return;

        try
        {
            AutomationElement? focused = AutomationElement.FocusedElement;
            NativeMethods.GetWindowThreadProcessId(handle, out uint processId);
            if (focused is not null && focused.Current.ProcessId == processId && IsEditable(focused))
                return;
        }
        catch (Exception ex) when (IsAutomationFailure(ex))
        {
            // Try the last known editor or search the active window.
        }

        if (previous is not null)
        {
            try
            {
                if (IsEditable(previous) && !previous.Current.IsOffscreen && StillActive())
                {
                    previous.SetFocus();
                    return;
                }
            }
            catch (Exception ex) when (IsAutomationFailure(ex))
            {
                // The view may have replaced the remembered editor.
            }
        }

        try
        {
            AutomationElement window = AutomationElement.FromHandle(handle);
            var edit = new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.IsKeyboardFocusableProperty, true),
                new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
            AutomationElement? document = window.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
            // Avoid selecting the browser address bar when the document has its own controls.
            foreach (AutomationElement element in (document ?? window).FindAll(TreeScope.Descendants, edit))
            {
                if (IsEditable(element) && StillActive())
                {
                    element.SetFocus();
                    break;
                }
            }
        }
        catch (Exception ex) when (IsAutomationFailure(ex))
        {
            // Some external applications do not expose a focusable input control.
        }
    }

    private static bool IsEditable(AutomationElement element) =>
        (element.Current.ControlType == ControlType.Edit || element.Current.ControlType == ControlType.Document) &&
        element.Current.IsEnabled && !element.Current.IsPassword &&
        (!element.TryGetCurrentPattern(ValuePattern.Pattern, out object value) ||
            !((ValuePattern)value).Current.IsReadOnly);

    private static bool IsAutomationFailure(Exception ex) =>
        ex is COMException or ElementNotAvailableException or InvalidOperationException or UnauthorizedAccessException;
}
