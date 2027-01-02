using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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

    private void InitializeExternalWindowEvents()
    {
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
        _windowDrag = null;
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

        if (eventType == NativeMethods.EVENT_SYSTEM_MOVESIZESTART)
        {
            _windowDrag = null;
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
            return;
        }

        if (_windowDrag is not { } drag || drag.Handle != window)
            return;
        _windowDrag = null;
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
            _requestedDestination is not null || (handle == _activeAppHandle && !restoreHost) ||
            !_managedApps.TryGetValue(handle, out ManagedApp? app) || !IsSameWindow(handle, app))
            return false;

        if (restoreHost)
        {
            _parkedMinimizedWithHost.Remove(handle);
            WindowState = WindowState.Normal;
        }
        _ = ActivateAsync(app.Destination, allowLaunch: false);
        return true;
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
        bool overFrame = ContainsDropPoint(FrameLayoutRoot, screenPoint);
        if (!overFrame && !ContainsDropPoint(SidebarPanel, screenPoint))
            return;

        OpenWindow? window = WindowFinder.ListOpenWindows(OwnHandle)
            .FirstOrDefault(candidate => candidate.Handle == drag.Handle && candidate.ProcessId == drag.ProcessId);
        if (window is null || !WindowFinder.IsCurrentWindow(window))
            return;

        PruneAppBindings();
        Destination? existing = _appBindings.FirstOrDefault(binding => binding.Value.Handle == window.Handle).Key;
        if (existing is not null)
        {
            await ActivateAsync(existing, allowLaunch: false);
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

    private static bool ContainsDropPoint(FrameworkElement element, Point screenPoint) =>
        new Rect(new Size(element.ActualWidth, element.ActualHeight)).Contains(element.PointFromScreen(screenPoint));

    private Destination? SidebarTabAt(Point screenPoint)
    {
        Point localPoint = SidebarScrollViewer.PointFromScreen(screenPoint);
        if (!new Rect(new Size(SidebarScrollViewer.ActualWidth, SidebarScrollViewer.ActualHeight)).Contains(localPoint))
            return null;

        for (DependencyObject? node = SidebarScrollViewer.InputHitTest(localPoint) as DependencyObject;
             node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is Button { Tag: Destination destination })
                return destination;
        }
        return null;
    }
}
