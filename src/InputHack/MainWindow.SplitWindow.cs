using System.Windows;

namespace InputHack;

public partial class MainWindow
{
    private IntPtr _secondAppHandle;

    private bool IsDisplayedAppHandle(IntPtr handle) =>
        handle != IntPtr.Zero && (handle == _activeAppHandle || handle == _secondAppHandle);

    private bool HasPrimaryWindow() => _active is { IsWeb: true } web
        ? _webViews.TryGetValue(web, out var view) && GetWebCore(view) is not null
        : TryGetDisplayedActiveApp(out _);

    private bool TryGetDisplayedSecondApp(out IntPtr handle)
    {
        handle = _secondAppHandle;
        return handle != IntPtr.Zero && _managedApps.TryGetValue(handle, out ManagedApp? app) &&
            IsSameWindow(handle, app) && NativeMethods.IsWindowVisible(handle) && !NativeMethods.IsIconic(handle);
    }

    private (Rect Left, Rect Right) GetSplitBounds()
    {
        double gap = Math.Min(16 / Math.Max(1, FrameGrid.ActualWidth), 0.25);
        var (left, right) = FramePlacement.SplitHorizontally(gap);
        return (GetPlacementBounds(left), GetPlacementBounds(right));
    }

    private async Task AddSecondWindowFromMenuAsync(Destination tab)
    {
        if (!CanAddSecondWindow(tab))
            return;
        var dialog = new RegisterWindow(() => ListBindableWindows(), tab)
        {
            Owner = this,
            Title = $"창 추가 · {tab.DisplayName}",
        };
        if (dialog.ShowDialog() != true || dialog.SelectedWindow is not { } selected)
            return;

        if (_active != tab)
            await ActivateAsync(tab);
        TryAddSecondWindow(tab, selected);
    }

    private bool CanAddSecondWindow(Destination tab) =>
        !_closed && !tab.IsEmpty && tab.SecondWindow is null && _state.Destinations.Contains(tab);

    private bool TryAddSecondWindow(Destination tab, OpenWindow window)
    {
        if (_active != tab || !CanAddSecondWindow(tab))
            return false;
        Destination second = Destination.FromWindow(window);
        if (!CanBindWindow(second, window))
            return false;

        if (!TryDisplaySecondWindow(tab, second, window))
        {
            MessageBox.Show(this, "두 창이 들어갈 공간이 부족합니다. 액자를 넓힌 뒤 다시 추가해 주세요.",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        EndDestinationUsage(tab);
        tab.SecondWindow = second;
        _appBindings[second] = window;
        SyncFrameContent();
        SaveState();
        RebuildIcons();
        BringDestinationToForeground(window.Handle);
        return true;
    }

    private bool TryDisplaySecondWindow(Destination tab, Destination second, OpenWindow window)
    {
        if (_active != tab || IsModalOpen || WindowState == WindowState.Minimized ||
            FrameGrid.ActualWidth <= 0 || FrameGrid.ActualHeight <= 0)
            return false;
        if (_secondAppHandle == window.Handle)
            return true;
        if (_secondAppHandle != IntPtr.Zero || GetOrTrackApp(window, second) is null)
            return false;

        IntPtr handle = window.Handle;
        _syncingApp = true;
        try
        {
            if (!WindowFinder.ParkBehind(handle, OwnHandle, Topmost) ||
                !FitDisplayedPair(tab, handle, restoreSecond: true) || !RevealApp(handle))
            {
                RestoreApp(handle);
                if (TryGetDisplayedActiveApp(out IntPtr first))
                    FitAppWindow(first, FrameBoundsToScreen(GetPlacementBounds(tab.GetFramePlacement())), restore: false);
                return false;
            }

            _secondAppHandle = handle;
            _parkedMinimizedWithHost.Remove(handle);
            WindowFinder.SetStacking(handle, Topmost, raise: true);
            return true;
        }
        finally
        {
            _syncingApp = false;
        }
    }

    private bool FitDisplayedPair(Destination tab, IntPtr second, bool restoreSecond)
    {
        var (left, right) = GetSplitBounds();
        bool hasFirst = HasPrimaryWindow();
        if (TryGetDisplayedActiveApp(out IntPtr first) &&
            !FitAppWindow(first, FrameBoundsToScreen(left), restore: NativeMethods.IsZoomed(first)))
            return false;
        Rect secondBounds = hasFirst ? right : GetFrameContentBounds(tab);
        return FitAppWindow(second, FrameBoundsToScreen(secondBounds), restoreSecond || NativeMethods.IsZoomed(second));
    }

    private void RestoreSecondWindowForTab(Destination tab)
    {
        if (tab.SecondWindow is not { } second || (_secondAppHandle != IntPtr.Zero && _active == tab) ||
            FindAppWindow(second) is not { } window || !NativeMethods.IsWindowVisible(window.Handle))
            return;
        if (_active != tab)
        {
            if (!TrySwitchAwayFromApp())
                return;
            _active = tab;
            UpdateDestinationSelection();
            ShowPlaceholder(tab.DisplayName);
        }
        TryDisplaySecondWindow(tab, second, window);
    }

    private bool SyncDisplayedPair()
    {
        if (_syncingApp || _closed || _active is not { } tab || NativeMethods.IsIconic(OwnHandle) ||
            PresentationSource.FromVisual(FrameGrid) is null)
            return false;
        IntPtr second = _secondAppHandle;
        if (!TryGetDisplayedSecondApp(out _))
        {
            _secondAppHandle = IntPtr.Zero;
            if (_managedApps.TryGetValue(second, out ManagedApp? app) && !IsSameWindow(second, app))
                RestoreApp(second);
            return SyncActiveAppWindow();
        }

        if (_activeAppHandle != IntPtr.Zero &&
            (!_managedApps.TryGetValue(_activeAppHandle, out ManagedApp? firstApp) || !IsSameWindow(_activeAppHandle, firstApp)))
        {
            IntPtr closedFirst = _activeAppHandle;
            _activeAppHandle = IntPtr.Zero;
            RestoreApp(closedFirst);
        }
        bool hasFirst = TryGetDisplayedActiveApp(out IntPtr first);
        var (left, right) = GetSplitBounds();
        Rect target = FrameBoundsToScreen(HasPrimaryWindow() ? right : GetFrameContentBounds(tab));
        bool changing = !_appFits.TryGetValue(second, out var secondFit) || secondFit.Target != target ||
            hasFirst && (!_appFits.TryGetValue(first, out var firstFit) || firstFit.Target != FrameBoundsToScreen(left));
        bool fitted;
        _syncingApp = true;
        try
        {
            if (changing && !IsModalOpen)
            {
                WindowFinder.ParkBehind(second, OwnHandle, Topmost);
                if (hasFirst)
                    WindowFinder.ParkBehind(first, OwnHandle, Topmost);
            }
            fitted = FitDisplayedPair(tab, second, restoreSecond: false);
            if (!fitted)
            {
                RestoreApp(second);
                _secondAppHandle = IntPtr.Zero;
            }
            if (changing && !IsModalOpen)
                KeepDisplayedAppsInFront();
        }
        finally
        {
            _syncingApp = false;
        }
        return fitted ? hasFirst : SyncActiveAppWindow();
    }

    private bool ParkSecondWindow()
    {
        if (!TryGetDisplayedSecondApp(out IntPtr handle))
        {
            _secondAppHandle = IntPtr.Zero;
            return true;
        }
        if (!WindowFinder.ParkBehind(handle, OwnHandle, Topmost))
            return false;
        _secondAppHandle = IntPtr.Zero;
        return true;
    }

    private void ReleaseSecondWindow(Destination tab)
    {
        if (tab.SecondWindow is not { } second)
            return;
        EndDestinationUsage(tab);
        if (_active == tab)
            _secondAppHandle = IntPtr.Zero;
        tab.SecondWindow = null;
        if (tab.Preview?.SourceId == second.Id)
            tab.Preview = null;
        _appBindings.Remove(second);
        foreach (IntPtr handle in _managedApps.Where(pair => pair.Value.Destination == second)
                     .Select(pair => pair.Key).ToArray())
            RestoreApp(handle);
    }

    private void KeepDisplayedAppsInFront()
    {
        if (TryGetDisplayedActiveApp(out IntPtr first) && WindowFinder.IsBehind(first, OwnHandle))
            WindowFinder.KeepActiveAppInFront(first, OwnHandle);
        if (TryGetDisplayedSecondApp(out IntPtr second) && WindowFinder.IsBehind(second, OwnHandle))
            WindowFinder.KeepActiveAppInFront(second, OwnHandle);
    }
}
