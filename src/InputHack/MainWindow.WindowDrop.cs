using System.Windows;
using System.Windows.Threading;

namespace InputHack;

public partial class MainWindow
{
    private sealed record WindowDrag(IntPtr Handle, uint ProcessId, NativeMethods.RECT Bounds,
        NativeMethods.POINT Cursor, uint Dpi, bool Maximized);

    private NativeMethods.WinEventProc? _windowEventCallback;
    private IntPtr _windowMoveHook;
    private IntPtr _windowForegroundHook;
    private WindowDrag? _windowDrag;
    private readonly DispatcherTimer _windowDropHintTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private bool _fileRegistrationHint;
    private bool _windowRegistrationHint;

    private void InitializeExternalWindowEvents()
    {
        _windowDropHintTimer.Tick += (_, _) => RefreshWindowDropHint();
        _windowEventCallback = OnExternalWindowEvent;
        const uint flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;
        _windowMoveHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_MOVESIZESTART, NativeMethods.EVENT_SYSTEM_MOVESIZEEND,
            IntPtr.Zero, _windowEventCallback, 0, 0, flags);
        _windowForegroundHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _windowEventCallback, 0, 0, flags);
    }

    private void DisposeExternalWindowEvents()
    {
        if (_windowMoveHook != IntPtr.Zero)
            NativeMethods.UnhookWinEvent(_windowMoveHook);
        if (_windowForegroundHook != IntPtr.Zero)
            NativeMethods.UnhookWinEvent(_windowForegroundHook);
        _windowMoveHook = IntPtr.Zero;
        _windowForegroundHook = IntPtr.Zero;
        ClearWindowDrag();
    }

    private void OnExternalWindowEvent(IntPtr hook, uint eventType, IntPtr window, int objectId,
        int childId, uint eventThread, uint eventTime)
    {
        if (window == IntPtr.Zero || objectId != 0 || childId != 0)
            return;
        if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND && hook == _windowForegroundHook)
        {
            if (_managedApps.ContainsKey(window))
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    if (NativeMethods.GetForegroundWindow() == window)
                        FollowManagedAppForeground(window);
                });
            }
            return;
        }
        if (hook != _windowMoveHook)
            return;

        if (IsDisplayedAppHandle(window) && TryGetDisplayedSecondApp(out _) && HasPrimaryWindow())
        {
            if (eventType == NativeMethods.EVENT_SYSTEM_MOVESIZESTART)
                NativeMethods.PostMessage(window, NativeMethods.WM_CANCELMODE, IntPtr.Zero, IntPtr.Zero);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, SyncFrameWindowPositions);
            return;
        }

        if (eventType == NativeMethods.EVENT_SYSTEM_MOVESIZESTART)
        {
            ClearWindowDrag();
            if (_closed || _applyingUpdate || IsModalOpen || WindowState == WindowState.Minimized ||
                _managedApps.ContainsKey(window))
                return;

            int button = NativeMethods.GetSystemMetrics(NativeMethods.SM_SWAPBUTTON) == 0
                ? NativeMethods.VK_LBUTTON : NativeMethods.VK_RBUTTON;
            if (NativeMethods.GetAsyncKeyState(button) >= 0 ||
                NativeMethods.GetWindowThreadProcessId(window, out uint processId) == 0 ||
                !NativeMethods.GetCursorPos(out var cursor) || !NativeMethods.GetWindowRect(window, out var bounds))
                return;

            _windowDrag = new WindowDrag(window, processId, bounds, cursor,
                NativeMethods.GetDpiForWindow(window), NativeMethods.IsZoomed(window));
            _windowDropHintTimer.Start();
            return;
        }

        if (_windowDrag is not { } drag || drag.Handle != window)
            return;
        ClearWindowDrag();
        if (NativeMethods.GetWindowThreadProcessId(window, out uint currentProcess) == 0 ||
            currentProcess != drag.ProcessId || !NativeMethods.GetCursorPos(out var drop) ||
            !NativeMethods.GetWindowRect(window, out var finalBounds) || !WasWindowMoved(drag, finalBounds, drop))
            return;

        // 창의 이동이 끝나고 제어가 메시지 루프로 돌아온 뒤, 탭 전환과 재배치를 처리한다.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(async () => await AcceptWindowDropAsync(drag, drop)));
    }

    private bool FollowManagedAppForeground(IntPtr handle)
    {
        bool restoreHost = WindowState == WindowState.Minimized;
        if (_closed || _applyingUpdate || IsModalOpen || _syncingApp || _draggedDestination is not null ||
            _requestedDestination is not null || (IsDisplayedAppHandle(handle) && !restoreHost) ||
            !_managedApps.TryGetValue(handle, out ManagedApp? app) || !IsSameWindow(handle, app))
            return false;

        if (restoreHost)
        {
            _parkedMinimizedWithHost.Remove(handle);
            WindowState = WindowState.Normal;
        }
        Destination? tab = _state.Destinations.FirstOrDefault(candidate =>
            candidate == app.Destination || candidate.SecondWindow == app.Destination);
        if (tab is null)
            return false;
        _ = ActivateFromExternalWindowAsync(tab, handle);
        return true;
    }

    private async Task ActivateFromExternalWindowAsync(Destination tab, IntPtr handle)
    {
        await ActivateAsync(tab, allowLaunch: false);
        if (_active == tab && _secondAppHandle == handle)
            BringDestinationToForeground(handle);
    }

    private void SetFileRegistrationHint(bool visible)
    {
        _fileRegistrationHint = visible;
        UpdateSidebarRegistrationHint();
    }

    private void UpdateSidebarRegistrationHint() =>
        SidebarRegistrationHint.Visibility = _fileRegistrationHint || _windowRegistrationHint
            ? Visibility.Visible : Visibility.Collapsed;

    private void ClearWindowDrag()
    {
        _windowDrag = null;
        _windowDropHintTimer.Stop();
        _windowRegistrationHint = false;
        UpdateSidebarRegistrationHint();
        FrameWindowDropPopup.IsOpen = false;
    }

    private void RefreshWindowDropHint()
    {
        if (_windowDrag is not { } drag || !NativeMethods.IsWindow(drag.Handle))
        {
            ClearWindowDrag();
            return;
        }
        int button = NativeMethods.GetSystemMetrics(NativeMethods.SM_SWAPBUTTON) == 0
            ? NativeMethods.VK_LBUTTON : NativeMethods.VK_RBUTTON;
        // MOVEEND may still be queued when the mouse button is released.
        bool dragging = NativeMethods.GetAsyncKeyState(button) < 0 && !_closed && !IsModalOpen &&
            WindowState != WindowState.Minimized && PresentationSource.FromVisual(SidebarPanel) is not null;
        if (!dragging)
            _windowDropHintTimer.Stop();
        Point? position = dragging && NativeMethods.GetCursorPos(out var cursor) &&
            NativeMethods.GetWindowRect(drag.Handle, out var bounds) && WasWindowMoved(drag, bounds, cursor)
            ? new Point(cursor.X, cursor.Y) : null;
        UpdateWindowDropHints(position, drag.Handle);
    }

    private void UpdateWindowDropHints(Point? position, IntPtr handle)
    {
        _windowRegistrationHint = position is { } point && ContainsDropPoint(SidebarPanel, point);
        UpdateSidebarRegistrationHint();
        bool showFrameHint = position is { } framePoint && CanAcceptFrameWindowDrop(handle) &&
            ContainsDropPoint(FrameLayoutRoot, framePoint);
        if (showFrameHint)
            FrameWindowDropPopup.HorizontalOffset = Math.Max(0, (FrameLayoutRoot.ActualWidth - 124) / 2);
        FrameWindowDropPopup.IsOpen = showFrameHint;
    }

    private static bool WasWindowMoved(WindowDrag drag, NativeMethods.RECT bounds, NativeMethods.POINT drop)
    {
        if (drag.Bounds.Left == bounds.Left && drag.Bounds.Top == bounds.Top)
            return false;
        if (Math.Abs(drop.X - drag.Cursor.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(drop.Y - drag.Cursor.Y) < SystemParameters.MinimumVerticalDragDistance)
            return false;
        if (drag.Maximized)
            return true;

        uint dpi = NativeMethods.GetDpiForWindow(drag.Handle);
        double scale = dpi == 0 || drag.Dpi == 0 ? 1 : (double)dpi / drag.Dpi;
        return Math.Abs(bounds.Right - bounds.Left - (drag.Bounds.Right - drag.Bounds.Left) * scale) <= 3 &&
            Math.Abs(bounds.Bottom - bounds.Top - (drag.Bounds.Bottom - drag.Bounds.Top) * scale) <= 3;
    }

    private async Task AcceptWindowDropAsync(WindowDrag drag, NativeMethods.POINT cursor)
    {
        if (_closed || _applyingUpdate || IsModalOpen || WindowState == WindowState.Minimized ||
            _windowMoveHook == IntPtr.Zero || PresentationSource.FromVisual(FrameGrid) is null)
            return;

        var screenPoint = new Point(cursor.X, cursor.Y);
        bool overSidebar = ContainsDropPoint(SidebarPanel, screenPoint);
        bool overFrame = ContainsDropPoint(FrameLayoutRoot, screenPoint) && CanAcceptFrameWindowDrop(drag.Handle);
        if (!overSidebar && !overFrame)
            return;

        OpenWindow? window = WindowFinder.ListOpenWindows(OwnHandle)
            .FirstOrDefault(candidate => candidate.Handle == drag.Handle && candidate.ProcessId == drag.ProcessId);
        if (window is null || !WindowFinder.IsCurrentWindow(window))
            return;

        PruneAppBindings();
        if (overFrame && _active is { IsEmpty: false } splitTab)
        {
            TryAddSecondWindow(splitTab, window);
            return;
        }
        Destination? existing = _appBindings.FirstOrDefault(binding => binding.Value.Handle == window.Handle).Key;
        if (existing is not null)
        {
            if (overSidebar)
            {
                Destination? tab = _state.Destinations.FirstOrDefault(candidate =>
                    candidate == existing || candidate.SecondWindow == existing);
                if (tab is not null)
                    await ActivateFromExternalWindowAsync(tab, window.Handle);
            }
            return;
        }

        Destination? target = overFrame ? _active : SidebarTabAt(screenPoint);
        Destination content = Destination.FromWindow(window);
        if (target is { IsEmpty: true })
        {
            target.AttachContent(content);
            _appBindings.Add(target, window);
            SaveState();
            RebuildIcons();
        }
        else
        {
            target = content;
            _appBindings.Add(target, window);
            AddDestination(target);
        }
        await ActivateAsync(target, allowLaunch: false);
    }

    private bool CanAcceptFrameWindowDrop(IntPtr handle) =>
        _requestedDestination is null && _active is { SecondWindow: null } &&
        !_appBindings.Values.Any(window => window.Handle == handle);

    private static bool ContainsDropPoint(FrameworkElement element, Point screenPoint) =>
        new Rect(new Size(element.ActualWidth, element.ActualHeight)).Contains(element.PointFromScreen(screenPoint));

    private Destination? SidebarTabAt(Point screenPoint)
    {
        Point localPoint = SidebarScrollViewer.PointFromScreen(screenPoint);
        return SidebarViewportContains(localPoint)
            ? (Destination?)SidebarTabAtViewportPoint(localPoint)?.Tag : null;
    }
}
