using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Threading;

namespace InputHack;

internal sealed class DirectKeyboardHook(Action<Destination> onShortcut) : IDisposable
{
    internal sealed record Snapshot(nint Host, nint Primary,
        Destination[] NumberTargets, Destination[] TabTargets, Destination? Selected, bool HostEditorFocused)
    {
        public bool OwnsForeground(nint window) =>
            window != 0 && (window == Host || window == Primary);
    }

    private const int KeyDown = 0x0100;
    private const int KeyUp = 0x0101;
    private const int SystemKeyUp = 0x0105;
    private const int TabKey = 0x09;
    private const int TabSequenceTimeoutMs = 10_000;

    private readonly TaskCompletionSource<bool> _registration = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly HashSet<int> _capturedKeys = new();
    private readonly HashSet<int> _editorKeys = new();
    private readonly object _focusObserverSignal = new();
    private Dispatcher? _dispatcher;
    private Snapshot? _snapshot;
    private NativeEditorFocus? _nativeEditorFocus;
    private bool _nativeFocusRefresh;
    private int _stopped;
    private int _resetVersion;
    private int _sequenceVersion;
    private long _lastTabAt;
    private long _handoffUntil;
    private Destination[] _tabSequence = [];
    private Destination? _tabCursor;

    private sealed record NativeEditorFocus(nint Foreground, nint Control);

    public Task<bool> StartAsync()
    {
        new Thread(Run) { IsBackground = true, Name = "InputHack keyboard hook" }.Start();
        new Thread(ObserveNativeEditorFocus) { IsBackground = true, Name = "InputHack editor focus" }.Start();
        return _registration.Task;
    }

    public void Publish(Snapshot snapshot)
    {
        Snapshot? previous = Interlocked.Exchange(ref _snapshot, snapshot);
        if (previous?.Primary != snapshot.Primary)
            RequestNativeFocusRefresh();
    }

    public bool IsTabSequenceActive(long now)
    {
        long last = Volatile.Read(ref _lastTabAt);
        return last != 0 && now - last < TabSequenceTimeoutMs;
    }

    public void ResetTabSequence()
    {
        Interlocked.Increment(ref _resetVersion);
        Volatile.Write(ref _lastTabAt, 0);
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _stopped, 1);
        RequestNativeFocusRefresh();
        Volatile.Read(ref _dispatcher)?.BeginInvokeShutdown(DispatcherPriority.Send);
    }

    private void Run()
    {
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        Volatile.Write(ref _dispatcher, dispatcher);
        if (Volatile.Read(ref _stopped) != 0)
        {
            Volatile.Write(ref _dispatcher, null);
            _registration.TrySetResult(false);
            return;
        }

        KeyboardCallback callback = HandleKey;
        nint hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0);
        _registration.TrySetResult(hook != 0);
        if (hook == 0)
        {
            Volatile.Write(ref _dispatcher, null);
            return;
        }

        try
        {
            Dispatcher.Run();
        }
        finally
        {
            UnhookWindowsHookEx(hook);
            GC.KeepAlive(callback);
            Volatile.Write(ref _dispatcher, null);
        }
    }

    private nint HandleKey(int code, nint message, nint data)
    {
        if (code != 0 || Volatile.Read(ref _stopped) != 0)
            return CallNextHookEx(0, code, message, data);

        int key = Marshal.ReadInt32(data);
        int digit = key switch
        {
            >= 0x30 and <= 0x39 => key - 0x30,
            >= 0x60 and <= 0x69 => key - 0x60,
            _ => -1,
        };
        if (key != TabKey && digit < 0)
            return CallNextHookEx(0, code, message, data);
        if (message == KeyUp || message == SystemKeyUp)
        {
            _editorKeys.Remove(key);
            return _capturedKeys.Remove(key) ? 1 : CallNextHookEx(0, code, message, data);
        }
        if (message != KeyDown || Volatile.Read(ref _snapshot) is not { } snapshot)
            return CallNextHookEx(0, code, message, data);
        if (_capturedKeys.Contains(key))
            return 1;
        if (_editorKeys.Contains(key))
            return CallNextHookEx(0, code, message, data);

        long now = Environment.TickCount64;
        nint foreground = NativeMethods.GetForegroundWindow();
        bool inHandoff = now < _handoffUntil && (foreground == 0 || foreground == NativeMethods.GetShellWindow());
        if (!snapshot.OwnsForeground(foreground) && !inHandoff)
        {
            _handoffUntil = 0;
            return CallNextHookEx(0, code, message, data);
        }

        if (!NativeMethods.IsWindowEnabled(snapshot.Host) || Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C))
            return CallNextHookEx(0, code, message, data);

        if ((foreground == snapshot.Host && snapshot.HostEditorFocused) ||
            (foreground == snapshot.Primary && IsNativeEditorFocused(foreground)))
        {
            _handoffUntil = 0;
            _editorKeys.Add(key);
            ResetTabSequence();
            return CallNextHookEx(0, code, message, data);
        }

        bool shift = Held(0x10);
        int index = (digit + 9) % 10;
        Destination? target = key == TabKey ? TabTarget(snapshot, now, shift)
            : !shift && index < snapshot.NumberTargets.Length ? snapshot.NumberTargets[index] : null;
        if (target is null)
            return CallNextHookEx(0, code, message, data);

        _handoffUntil = now + 750;
        _capturedKeys.Add(key);
        if (key != TabKey)
            _tabCursor = target;
        onShortcut(target);
        return 1;
    }

    private bool IsNativeEditorFocused(nint foreground)
    {
        nint control = GetFocusedControl(foreground);
        if (control == 0)
            return false;
        if (Volatile.Read(ref _nativeEditorFocus) is { } editor &&
            editor.Foreground == foreground && editor.Control == control)
            return true;

        var className = new StringBuilder(64);
        GetClassName(control, className, className.Capacity);
        string name = className.ToString();
        return name.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase);
    }

    private static nint GetFocusedControl(nint foreground)
    {
        if (foreground == 0)
            return 0;
        uint thread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var info = new NativeMethods.GUITHREADINFO { Size = Marshal.SizeOf<NativeMethods.GUITHREADINFO>() };
        return thread != 0 && NativeMethods.GetGUIThreadInfo(thread, ref info) &&
            (info.Focus == foreground || NativeMethods.IsChild(foreground, info.Focus)) ? info.Focus : 0;
    }

    // UI Automation providers can block, so observe focus on a separate thread.
    private void ObserveNativeEditorFocus()
    {
        if (!_registration.Task.GetAwaiter().GetResult() || Volatile.Read(ref _stopped) != 0)
            return;

        AutomationFocusChangedEventHandler focusChanged = (_, _) => RequestNativeFocusRefresh();
        try
        {
            Automation.AddAutomationFocusChangedEventHandler(focusChanged);
            try
            {
                RequestNativeFocusRefresh();
                while (WaitForNativeFocusRefresh())
                    UpdateNativeEditorFocus();
            }
            finally
            {
                Automation.RemoveAutomationFocusChangedEventHandler(focusChanged);
            }
        }
        catch (Exception ex) when (IsAutomationFailure(ex))
        {
            // Classic Win32 edit controls are still recognized if accessibility is unavailable.
        }
    }

    private void RequestNativeFocusRefresh()
    {
        lock (_focusObserverSignal)
        {
            _nativeFocusRefresh = true;
            Monitor.Pulse(_focusObserverSignal);
        }
    }

    private bool WaitForNativeFocusRefresh()
    {
        lock (_focusObserverSignal)
        {
            while (!_nativeFocusRefresh && Volatile.Read(ref _stopped) == 0)
                Monitor.Wait(_focusObserverSignal);
            _nativeFocusRefresh = false;
            return Volatile.Read(ref _stopped) == 0;
        }
    }

    private void UpdateNativeEditorFocus()
    {
        NativeEditorFocus? editor = null;
        try
        {
            nint foreground = NativeMethods.GetForegroundWindow();
            if (foreground != 0 && Volatile.Read(ref _snapshot)?.Primary == foreground)
            {
                nint control = GetFocusedControl(foreground);
                AutomationElement? element = AutomationElement.FocusedElement;
                if (control != 0 && element?.Current.ControlType == ControlType.Edit &&
                    element.Current.HasKeyboardFocus && NativeMethods.GetForegroundWindow() == foreground &&
                    GetFocusedControl(foreground) == control)
                    editor = new(foreground, control);
            }
        }
        catch (Exception ex) when (IsAutomationFailure(ex))
        {
        }

        lock (_focusObserverSignal)
        {
            if (!_nativeFocusRefresh)
                Volatile.Write(ref _nativeEditorFocus, editor);
        }
    }

    private static bool IsAutomationFailure(Exception ex) =>
        ex is COMException or ElementNotAvailableException or InvalidOperationException or UnauthorizedAccessException;

    private Destination? TabTarget(Snapshot snapshot, long now, bool reverse)
    {
        int resetVersion = Volatile.Read(ref _resetVersion);
        bool first = _sequenceVersion != resetVersion || !IsTabSequenceActive(now);
        if (first)
        {
            _sequenceVersion = resetVersion;
            _tabSequence = snapshot.TabTargets;
            _tabCursor = null;
        }

        var available = _tabSequence.Where(item => Array.IndexOf(snapshot.TabTargets, item) >= 0).ToArray();
        if (available.Length == 0)
            return null;

        Volatile.Write(ref _lastTabAt, now);
        if (first)
            return _tabCursor = available[0];

        var cursor = _tabCursor ?? snapshot.Selected;
        int current = Array.IndexOf(available, cursor);
        int next = current < 0 ? (reverse ? available.Length - 1 : 0)
            : (current + (reverse ? -1 : 1) + available.Length) % available.Length;
        return current == next ? null : _tabCursor = available[next];
    }

    private static bool Held(int key) => GetAsyncKeyState(key) < 0;

    private delegate nint KeyboardCallback(int code, nint message, nint data);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
    private static extern nint SetWindowsHookEx(int hook, KeyboardCallback callback, nint module, uint thread);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder className, int capacity);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);
}
