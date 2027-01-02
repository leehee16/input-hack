using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace InputHack;

public partial class MainWindow
{
    private readonly Dictionary<IntPtr, (Rect Target, NativeMethods.RECT Actual)> _appFits = new();
    private bool _syncingFrameContent;
    private Destination? _focusedWebDestination;

    private void ChangeFrameScale(Destination destination, int percent)
    {
        destination.FrameScalePercent = percent;
        destination.FramePlacement = null;
        ApplyFramePlacement();
    }

    private void EditFramePlacement(Destination destination)
    {
        var dialog = new FramePlacementWindow(destination, FrameGrid.ActualWidth, FrameGrid.ActualHeight)
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true)
            return;

        destination.FramePlacement = dialog.Placement;
        ApplyFramePlacement();
    }

    private void ApplyFramePlacement()
    {
        SyncFrameWindowPositions();
        RebuildIcons();
        SaveState();
    }

    private void SidebarSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!e.Canceled)
            SaveState();
    }

    private void SidebarSplitter_KeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right)
            SaveState();
    }

    private Rect GetFrameContentBounds(Destination? destination)
    {
        double width = FrameGrid.ActualWidth;
        double height = FrameGrid.ActualHeight;
        if (destination is null)
            return new Rect(0, 0, width, height);

        FramePlacement placement = destination.GetFramePlacement();
        return new Rect(placement.Left * width, placement.Top * height,
            placement.Width * width, placement.Height * height);
    }

    private Rect GetPhysicalFrameContentBounds(Destination? destination)
    {
        Rect bounds = GetFrameContentBounds(destination);
        return new Rect(FrameGrid.PointToScreen(bounds.TopLeft), FrameGrid.PointToScreen(bounds.BottomRight));
    }

    private static void PlaceInFrame(FrameworkElement element, Rect bounds)
    {
        Canvas.SetLeft(element, bounds.Left);
        Canvas.SetTop(element, bounds.Top);
        element.Width = bounds.Width;
        element.Height = bounds.Height;
    }

    private ManagedApp? GetOrTrackApp(OpenWindow window, Destination destination)
    {
        IntPtr handle = window.Handle;
        if (!WindowFinder.IsCurrentWindow(window))
            return null;
        if (_managedApps.TryGetValue(handle, out ManagedApp? app) && IsSameWindow(handle, app))
            return app.Destination == destination ? app : null;

        _appFits.Remove(handle);
        var placement = new NativeMethods.WINDOWPLACEMENT { Length = Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>() };
        if (!NativeMethods.GetWindowPlacement(handle, ref placement))
            return null;

        // 관리하기 전 z-order 이웃(바로 위 창)을 기억해 둔다. 복원할 때 그 바로 뒤로 되돌린다.
        // 이웃이 액자 자신이면 쓰지 않는다(그 뒤에 넣으면 다시 가려진다) — HWND_TOP 대체로 둔다.
        IntPtr originalPrev = NativeMethods.GetWindow(handle, NativeMethods.GW_HWNDPREV);
        if (originalPrev == OwnHandle)
            originalPrev = IntPtr.Zero;
        app = new ManagedApp(destination, window.ProcessId, placement, WindowFinder.IsTopmost(handle), originalPrev);
        _managedApps[handle] = app;
        return app;
    }

    /// <summary>
    /// 보고 있지 않은 하단 앱 창을 정리한다. 기본은 숨기지 않고 액자 바로 뒤로 내려 가리다(z-order).
    /// 액자가 최소화됐거나(forceHide) 액자에 맞지 않을 때는 액자가 덮지 못하므로 SW_HIDE한다.
    /// </summary>
    private void HideCompanion(IntPtr handle, bool forceHide = false)
    {
        if (handle == _activeAppHandle || !_managedApps.TryGetValue(handle, out ManagedApp? app) ||
            !IsSameWindow(handle, app))
            return;
        if (forceHide || WindowState == WindowState.Minimized)
        {
            NativeMethods.ShowWindow(handle, NativeMethods.SW_HIDE);
            return;
        }
        _parkedHiddenWithHost.Remove(handle);
        WindowFinder.ParkBehind(handle, OwnHandle, Topmost);
    }

    /// <summary>액자 최소화 직전: 액자 뒤에 가려 두었던 앱 창들은 액자가 덮지 못하므로 잠시 숨긴다.</summary>
    private void HideParkedApps()
    {
        foreach ((IntPtr handle, ManagedApp app) in _managedApps.ToArray())
        {
            if (handle == _activeAppHandle || !IsSameWindow(handle, app))
                continue;
            if (!NativeMethods.IsWindowVisible(handle) || NativeMethods.IsIconic(handle))
                continue;
            NativeMethods.ShowWindow(handle, NativeMethods.SW_HIDE);
            _parkedHiddenWithHost.Add(handle);
        }
    }

    /// <summary>액자 복원: 최소화 때 숨겼던 앱 창을 다시 액자 바로 뒤로 돌려놓는다.</summary>
    private void ShowParkedApps()
    {
        foreach (IntPtr handle in _parkedHiddenWithHost.ToArray())
        {
            _parkedHiddenWithHost.Remove(handle);
            if (!_managedApps.TryGetValue(handle, out ManagedApp? app) || !IsSameWindow(handle, app) ||
                NativeMethods.IsIconic(handle))
                continue;
            WindowFinder.ParkBehind(handle, OwnHandle, Topmost);
            NativeMethods.ShowWindow(handle, NativeMethods.SW_SHOWNOACTIVATE);
        }
    }

    /// <summary>액자 topmost 설정이 바뀌면(z-order 밴드 변경) 가려 둔 앱 창을 새 밴드의 액자 뒤로 다시 끼운다.</summary>
    private void ReparkParkedApps()
    {
        if (_closed || WindowState == WindowState.Minimized)
            return;
        foreach ((IntPtr handle, ManagedApp app) in _managedApps.ToArray())
        {
            if (handle == _activeAppHandle || !IsSameWindow(handle, app))
                continue;
            if (!NativeMethods.IsWindowVisible(handle) || NativeMethods.IsIconic(handle))
                continue;
            HideCompanion(handle);
        }
    }

    /// <summary>액자 이동·크기 변경 때 가려 둔 앱 창도 같은 위치·크기로 맞춰 액자 밖으로 드러나지 않게 한다.</summary>
    private void SyncParkedApps()
    {
        if (_closed || WindowState == WindowState.Minimized || PresentationSource.FromVisual(FrameGrid) is null)
            return;
        foreach ((IntPtr handle, ManagedApp app) in _managedApps.ToArray())
        {
            if (handle == _activeAppHandle || !IsSameWindow(handle, app))
                continue;
            if (!NativeMethods.IsWindowVisible(handle) || NativeMethods.IsIconic(handle) || NativeMethods.IsZoomed(handle))
                continue;
            FitAppWindow(handle, GetPhysicalFrameContentBounds(app.Destination), restore: false);
        }
    }

    /// <summary>
    /// 1초 확인 때마다: 가려 둔 앱 창이 스스로 앞으로 올라오면 다시 액자 뒤로 내리고,
    /// 보고 있는 앱 창이 뒤로 밀렸으면 액자 앞으로 다시 올린다.
    /// </summary>
    private void EnforceParkedApps()
    {
        if (_closed || _syncingApp || _syncingFrameContent || WindowState == WindowState.Minimized)
            return;
        if (IsModalOpen)
            return;
        foreach ((IntPtr handle, ManagedApp app) in _managedApps.ToArray())
        {
            if (handle == _activeAppHandle || !IsSameWindow(handle, app))
                continue;
            if (!NativeMethods.IsWindowVisible(handle) || NativeMethods.IsIconic(handle))
                continue;
            if (WindowFinder.IsBehind(handle, OwnHandle))
                continue;
            WindowFinder.ParkBehind(handle, OwnHandle, Topmost);
            if (NativeMethods.GetForegroundWindow() == handle)
                BringDestinationToForeground(_activeAppHandle != IntPtr.Zero ? _activeAppHandle : OwnHandle);
        }
        // 활성 앱 창이 액자 뒤로 밀렸으면 앱 창을 HWND_TOPMOST로 올리는 대신 액자를 앱 창 바로 뒤로 내린다
        // (Topmost 상태에서 열린 우클릭 메뉴 팝업을 앱 창이 덮지 않게).
        IntPtr active = _activeAppHandle;
        if (active != IntPtr.Zero && NativeMethods.IsWindowVisible(active) && !NativeMethods.IsIconic(active) &&
            WindowFinder.IsBehind(active, OwnHandle))
            WindowFinder.KeepActiveAppInFront(active, OwnHandle);
    }

    private void SyncFrameContent()
    {
        if (_syncingFrameContent || _closed || PresentationSource.FromVisual(FrameGrid) is null)
            return;
        _syncingFrameContent = true;
        try
        {
            PlaceInFrame(FrameMessage, GetFrameContentBounds(_active is { IsEmpty: true } ? null : _active));
            foreach (var (destination, view) in _webViews)
            {
                bool visible = _active == destination && GetWebCore(view) is not null;
                view.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (visible)
                    PlaceInFrame(view, GetFrameContentBounds(destination));
            }
        }
        finally
        {
            _syncingFrameContent = false;
        }
    }

    private bool FitAppWindow(IntPtr handle, Rect target, bool restore)
    {
        if (!NativeMethods.IsIconic(handle) && !NativeMethods.IsZoomed(handle) &&
            _appFits.TryGetValue(handle, out var fit) && fit.Target == target &&
            NativeMethods.GetWindowRect(handle, out var current) &&
            current.Left == fit.Actual.Left && current.Top == fit.Actual.Top &&
            current.Right == fit.Actual.Right && current.Bottom == fit.Actual.Bottom)
            return true;

        _appFits.Remove(handle);
        if (!WindowFinder.MoveIntoFrame(handle, target, restore, allowSmaller: true))
            return false;
        if (NativeMethods.GetWindowRect(handle, out var actual))
            _appFits[handle] = (target, actual);
        return true;
    }
}
