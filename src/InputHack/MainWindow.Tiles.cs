using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private const double TileGap = 8;
    private const double LayoutHeaderHeight = 36;
    private readonly Dictionary<Destination, (IntPtr Handle, int Slot)> _nativeTiles = new();
    private readonly Dictionary<Destination, int> _webTiles = new();
    private readonly HashSet<Destination> _failedWebTiles = new();
    private readonly HashSet<Destination> _openingTiles = new();
    private readonly List<Button> _tilePlaceholders = new();
    private readonly Dictionary<IntPtr, (Rect Target, NativeMethods.RECT Actual)> _appFits = new();
    private bool _syncingTiles;
    private Destination? _focusedWebTile;

    private Destination? ActiveLayout => _active is { IsLayout: true } ? _active : null;
    private int LayoutSlots => ActiveLayout is { } layout ? ValidSlotCount(layout.SlotCount) : 1;

    private static int ValidSlotCount(int count) => count is >= 1 and <= 4 ? count : 2;

    private static bool LayoutContains(Destination layout, Destination item) =>
        layout.LayoutItems.Take(ValidSlotCount(layout.SlotCount)).Contains(item.Id);

    private Destination? GetLayoutItem(Destination layout, int slot)
    {
        Guid? id = slot < layout.LayoutItems.Count ? layout.LayoutItems[slot] : null;
        return id is not null ? _state.Destinations.Find(item => item.Id == id && !item.IsLayout) : null;
    }

    private void MigratePinnedLayout()
    {
        int count = ValidSlotCount(_state.LayoutSlots);
        var pinned = _state.Destinations.Where(item => !item.IsLayout && item.PinnedInLayout).ToList();
        foreach (var group in pinned.Chunk(count == 1 ? 2 : count))
        {
            _state.Destinations.Add(new Destination
            {
                Kind = "layout",
                Name = "배치창",
                SlotCount = count == 1 ? 2 : count,
                LayoutItems = group.Select(item => (Guid?)item.Id).ToList(),
            });
        }
        foreach (Destination item in pinned)
            item.PinnedInLayout = false;
        _state.LayoutSlots = 1;
    }

    private async void Layout_Click(object sender, RoutedEventArgs e)
    {
        var layout = new Destination { Kind = "layout", Name = "배치창" };
        _state.Destinations.Add(layout);
        SaveState();
        RebuildIcons();
        await ActivateAsync(layout);
    }

    private async Task ActivateLayoutAsync(Destination layout, int version)
    {
        if (!TrySwitchAwayFromApp())
            return;
        _active = layout;
        FrameMessage.Visibility = Visibility.Collapsed;
        UpdateDestinationSelection();
        RefreshTiledLayout();
        if (GetLayoutItem(layout, 0) is { } first)
            await FocusLayoutItemAsync(first, version);
    }

    private void LayoutOptions_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveLayout is not { } layout)
            return;
        var menu = new ContextMenu { PlacementTarget = LayoutOptionsButton, Placement = PlacementMode.Bottom };
        var countMenu = new MenuItem { Header = "칸 수" };
        for (int count = 1; count <= 4; count++)
        {
            int slotCount = count;
            var option = new MenuItem { Header = $"{slotCount}칸", IsCheckable = true, IsChecked = LayoutSlots == slotCount };
            option.Click += (_, _) =>
            {
                layout.SlotCount = slotCount;
                SaveState();
                RefreshRunningStates();
            };
            countMenu.Items.Add(option);
        }
        menu.Items.Add(countMenu);
        menu.Items.Add(new Separator());
        for (int index = 0; index < LayoutSlots; index++)
            menu.Items.Add(CreateLayoutSlotMenu(layout, index));
        menu.IsOpen = true;
    }

    private MenuItem CreateLayoutSlotMenu(Destination layout, int index)
    {
        Destination? current = GetLayoutItem(layout, index);
        var menu = new MenuItem { Header = $"{index + 1}번 칸 · {current?.DisplayName ?? "비어 있음"}" };
        if (current is not null)
        {
            var clear = new MenuItem { Header = "칸 비우기" };
            clear.Click += (_, _) => AssignLayoutItem(layout, index, null);
            menu.Items.Add(clear);
            menu.Items.Add(new Separator());
        }
        var register = new MenuItem { Header = "새 앱 또는 웹 등록…" };
        register.Click += async (_, _) =>
        {
            if (ChooseDestination() is not { } item)
                return;
            _state.Destinations.Add(item);
            AssignLayoutItem(layout, index, item);
            RebuildIcons();
            await OpenLayoutItemAsync(layout, item);
        };
        menu.Items.Add(register);
        if (_state.Destinations.Any(item => !item.IsLayout))
            menu.Items.Add(new Separator());
        foreach (Destination item in _state.Destinations.Where(item => !item.IsLayout))
        {
            var option = new MenuItem { Header = item.DisplayName, IsCheckable = true, IsChecked = current == item };
            option.Click += async (_, _) =>
            {
                AssignLayoutItem(layout, index, item);
                await OpenLayoutItemAsync(layout, item);
            };
            menu.Items.Add(option);
        }
        return menu;
    }

    private MenuItem CreateAssignToLayoutMenu(Destination item)
    {
        var menu = new MenuItem { Header = "배치창에 넣기" };
        void Populate()
        {
            menu.Items.Clear();
            foreach (Destination layout in _state.Destinations.Where(destination => destination.IsLayout))
            {
                var workspace = new MenuItem { Header = layout.DisplayName };
                for (int index = 0; index < ValidSlotCount(layout.SlotCount); index++)
                {
                    int slot = index;
                    Destination? placed = GetLayoutItem(layout, slot);
                    var option = new MenuItem
                    {
                        Header = $"{slot + 1}번 칸 · {placed?.DisplayName ?? "비어 있음"}",
                        IsCheckable = true,
                        IsChecked = placed == item,
                    };
                    option.Click += (_, _) => AssignLayoutItem(layout, slot, item);
                    workspace.Items.Add(option);
                }
                menu.Items.Add(workspace);
            }
            if (menu.Items.Count == 0)
                menu.Items.Add(new MenuItem { Header = "먼저 배치창을 만들어 주세요", IsEnabled = false });
        }
        Populate();
        menu.SubmenuOpened += (_, e) =>
        {
            if (ReferenceEquals(e.Source, menu))
                Populate();
        };
        return menu;
    }

    private void AssignLayoutItem(Destination layout, int index, Destination? item)
    {
        if (index < 0 || index >= ValidSlotCount(layout.SlotCount) || item is { IsLayout: true })
            return;
        while (layout.LayoutItems.Count <= index)
            layout.LayoutItems.Add(null);
        if (item is not null)
        {
            for (int slot = 0; slot < layout.LayoutItems.Count; slot++)
                if (layout.LayoutItems[slot] == item.Id)
                    layout.LayoutItems[slot] = null;
        }
        layout.LayoutItems[index] = item?.Id;
        SaveState();
        RefreshRunningStates();
    }

    private async Task OpenLayoutItemAsync(Destination layout, Destination item)
    {
        if (!_openingTiles.Add(item))
            return;
        try
        {
            bool StillPlaced() => !_closed && ActiveLayout == layout && LayoutContains(layout, item);
            if (!StillPlaced())
                return;
            if (item.IsWeb)
            {
                _failedWebTiles.Remove(item);
                await EnsureDestinationWebViewAsync(item);
            }
            else if (await FindOrLaunchAppAsync(item, true, StillPlaced) is { } window &&
                     NativeMethods.IsIconic(window.Handle) && StillPlaced())
                NativeMethods.ShowWindow(window.Handle, NativeMethods.SW_SHOWNOACTIVATE);

            if (StillPlaced())
            {
                RefreshRunningStates();
                await FocusLayoutItemAsync(item, _activationVersion);
            }
        }
        finally
        {
            _openingTiles.Remove(item);
        }
    }

    private async Task FocusLayoutItemAsync(Destination item, int version)
    {
        if (_nativeTiles.TryGetValue(item, out var tile) && NativeMethods.IsWindowVisible(tile.Handle))
            BringDestinationToForeground(tile.Handle);
        else if (_webTiles.ContainsKey(item) && _webViews.TryGetValue(item, out var view) && view.IsVisible)
        {
            BringDestinationToForeground(OwnHandle);
            if (NativeMethods.GetForegroundWindow() == OwnHandle)
                view.Focus();
        }
        else
        {
            return;
        }
        await FocusDestinationInputAsync(item, version);
    }

    private void ChangeFrameScale(Destination destination, int percent)
    {
        destination.FrameScalePercent = percent;
        RebuildIcons();
        SyncActiveAppWindow();
        SaveState();
    }

    private Rect GetTileBounds(int slot, Destination? destination = null)
    {
        int rows = LayoutSlots >= 3 ? 2 : 1;
        bool spansRow = LayoutSlots == 3 && slot == 2;
        int columns = LayoutSlots == 1 || spansRow ? 1 : 2;
        int row = slot / 2;
        int column = spansRow ? 0 : slot % columns;
        double header = ActiveLayout is null ? 0 : LayoutHeaderHeight;
        double width = Math.Max(0, (FrameGrid.ActualWidth - TileGap * (columns - 1)) / columns);
        double height = Math.Max(0, (FrameGrid.ActualHeight - header - TileGap * (rows - 1)) / rows);
        double scale = destination is null ? 1 : Math.Clamp(destination.FrameScalePercent, 55, 100) / 100d;
        double scaledWidth = width * scale;
        double scaledHeight = height * scale;
        return new Rect(column * (width + TileGap) + (width - scaledWidth) / 2,
            header + row * (height + TileGap) + (height - scaledHeight) / 2, scaledWidth, scaledHeight);
    }

    private Rect GetPhysicalTileBounds(int slot, Destination? destination)
    {
        Rect bounds = GetTileBounds(slot, destination);
        return new Rect(FrameGrid.PointToScreen(bounds.TopLeft), FrameGrid.PointToScreen(bounds.BottomRight));
    }

    private static void PlaceInTile(FrameworkElement element, Rect bounds)
    {
        Canvas.SetLeft(element, bounds.Left);
        Canvas.SetTop(element, bounds.Top);
        element.Width = bounds.Width;
        element.Height = bounds.Height;
    }

    private void RefreshTiledLayout(Lazy<IReadOnlyList<OpenWindow>>? openWindows = null)
    {
        var requestedNative = new Dictionary<Destination, (IntPtr Handle, int Slot)>();
        _webTiles.Clear();
        if (ActiveLayout is { } layout && PresentationSource.FromVisual(FrameGrid) is not null)
        {
            var usedHandles = new HashSet<IntPtr>();
            for (int slot = 0; slot < LayoutSlots; slot++)
            {
                if (GetLayoutItem(layout, slot) is not { } item || !_runningDestinations.Contains(item))
                    continue;

                if (item.IsWeb)
                    _webTiles.TryAdd(item, slot);
                else if (FindAppWindow(item, openWindows) is { } window && usedHandles.Add(window.Handle) &&
                         GetOrTrackApp(window, item) is not null)
                    requestedNative.TryAdd(item, (window.Handle, slot));
            }
        }

        foreach (var (destination, tile) in _nativeTiles)
        {
            if (!requestedNative.TryGetValue(destination, out var next) || next.Handle != tile.Handle)
                HideCompanion(tile.Handle);
        }
        _nativeTiles.Clear();
        foreach (var (destination, tile) in requestedNative)
            _nativeTiles.Add(destination, tile);
        PublishDirectKeyTargets();
        SyncTiledLayout();
    }

    private ManagedApp? GetOrTrackApp(OpenWindow window, Destination destination)
    {
        IntPtr handle = window.Handle;
        if (_managedApps.TryGetValue(handle, out ManagedApp? app) && IsSameWindow(handle, app))
            return app;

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

    private bool IsTileHandle(IntPtr handle) =>
        _nativeTiles.Values.Any(tile => tile.Handle == handle);

    /// <summary>액자 최소화 직전: 액자 뒤에 가려 두었던 앱 창들은 액자가 덮지 못하므로 잠시 숨긴다.</summary>
    private void HideParkedApps()
    {
        foreach ((IntPtr handle, ManagedApp app) in _managedApps.ToArray())
        {
            if (handle == _activeAppHandle || IsTileHandle(handle) || !IsSameWindow(handle, app))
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
            if (handle == _activeAppHandle || IsTileHandle(handle) || !IsSameWindow(handle, app))
                continue;
            if (!NativeMethods.IsWindowVisible(handle) || NativeMethods.IsIconic(handle))
                continue;
            WindowFinder.ParkBehind(handle, OwnHandle, Topmost);
        }
    }

    /// <summary>액자 이동·크기 변경 때 가려 둔 앱 창도 같은 위치·크기로 맞춰 액자 밖으로 드러나지 않게 한다.</summary>
    private void SyncParkedApps()
    {
        if (_closed || WindowState == WindowState.Minimized || PresentationSource.FromVisual(FrameGrid) is null)
            return;
        foreach ((IntPtr handle, ManagedApp app) in _managedApps.ToArray())
        {
            if (handle == _activeAppHandle || IsTileHandle(handle) || !IsSameWindow(handle, app))
                continue;
            if (!NativeMethods.IsWindowVisible(handle) || NativeMethods.IsIconic(handle) || NativeMethods.IsZoomed(handle))
                continue;
            FitAppWindow(handle, GetPhysicalTileBounds(0, app.Destination), restore: false);
        }
    }

    /// <summary>
    /// 1초 확인 때마다: 가려 둔 앱 창이 스스로 앞으로 올라오면 다시 액자 뒤로 내리고,
    /// 보고 있는 앱 창이 뒤로 밀렸으면 액자 앞으로 다시 올린다.
    /// </summary>
    private void EnforceParkedApps()
    {
        if (_closed || _syncingApp || _syncingTiles || WindowState == WindowState.Minimized)
            return;
        foreach ((IntPtr handle, ManagedApp app) in _managedApps.ToArray())
        {
            if (handle == _activeAppHandle || IsTileHandle(handle) || !IsSameWindow(handle, app))
                continue;
            if (!NativeMethods.IsWindowVisible(handle) || NativeMethods.IsIconic(handle))
                continue;
            if (WindowFinder.IsBehind(handle, OwnHandle))
                continue;
            WindowFinder.ParkBehind(handle, OwnHandle, Topmost);
            if (NativeMethods.GetForegroundWindow() == handle)
                BringDestinationToForeground(_activeAppHandle != IntPtr.Zero ? _activeAppHandle : OwnHandle);
        }
        IntPtr active = _activeAppHandle;
        if (active != IntPtr.Zero && NativeMethods.IsWindowVisible(active) && !NativeMethods.IsIconic(active) &&
            WindowFinder.IsBehind(active, OwnHandle))
            WindowFinder.SetStacking(active, Topmost, raise: true);
    }

    private Button CreateTilePlaceholder(int slot)
    {
        var button = new Button
        {
            Style = (Style)FindResource("ChromeButtonStyle"),
            BorderBrush = (Brush)FindResource("EdgeBrush"),
            Background = (Brush)FindResource("PanelBrush"),
            Margin = new Thickness(1),
            AllowDrop = true,
        };
        button.Click += async (_, _) =>
        {
            if (ActiveLayout is not { } layout)
                return;
            if (GetLayoutItem(layout, slot) is { } item)
                await OpenLayoutItemAsync(layout, item);
            else
            {
                var context = new ContextMenu { PlacementTarget = button };
                context.Items.Add(CreateLayoutSlotMenu(layout, slot));
                context.IsOpen = true;
            }
        };
        button.DragOver += (_, e) =>
        {
            e.Effects = _draggedDestination is { IsLayout: false } &&
                e.Data.GetDataPresent(DestinationDragFormat, false) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        button.Drop += async (_, e) =>
        {
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            if (ActiveLayout is { } layout && _draggedDestination is { IsLayout: false } item &&
                e.Data.GetDataPresent(DestinationDragFormat, false))
            {
                AssignLayoutItem(layout, slot, item);
                e.Effects = DragDropEffects.Move;
                await OpenLayoutItemAsync(layout, item);
            }
        };
        Panel.SetZIndex(button, -1);
        return button;
    }

    private void SyncTiledLayout(bool raiseWindows = false)
    {
        if (_syncingTiles || _closed || PresentationSource.FromVisual(FrameGrid) is null)
            return;
        _syncingTiles = true;
        try
        {
            PlaceInTile(FrameMessage, GetTileBounds(0, _active));
            Destination? layout = ActiveLayout;
            LayoutOptionsButton.Visibility = layout is null ? Visibility.Collapsed : Visibility.Visible;
            int slots = layout is null ? 0 : LayoutSlots;
            for (int index = _tilePlaceholders.Count; index < slots; index++)
            {
                Button placeholder = CreateTilePlaceholder(index);
                _tilePlaceholders.Add(placeholder);
                FrameSurface.Children.Add(placeholder);
            }

            for (int index = 0; index < _tilePlaceholders.Count; index++)
            {
                Button placeholder = _tilePlaceholders[index];
                if (layout is null || index >= slots)
                {
                    placeholder.Visibility = Visibility.Collapsed;
                    continue;
                }
                Destination? item = GetLayoutItem(layout, index);
                placeholder.Visibility = Visibility.Visible;
                placeholder.Content = item is null ? $"{index + 1}번 칸 · 탭 넣기"
                    : _failedWebTiles.Contains(item) ? $"{item.DisplayName}\n브라우저를 다시 열려면 클릭하세요."
                    : $"{index + 1}번 칸 · {item.DisplayName} 열기";
                PlaceInTile(placeholder, GetTileBounds(index));
            }

            foreach (var (destination, view) in _webViews)
            {
                int slot = _active == destination ? 0 : _webTiles.GetValueOrDefault(destination, -1);
                view.Visibility = slot >= 0 && GetWebCore(view) is not null ? Visibility.Visible : Visibility.Collapsed;
                if (view.Visibility == Visibility.Visible)
                    PlaceInTile(view, GetTileBounds(slot, destination));
            }

            if (WindowState == WindowState.Minimized)
                return;
            foreach (var (destination, tile) in _nativeTiles)
            {
                IntPtr handle = tile.Handle;
                if (handle == _activeAppHandle || !_managedApps.TryGetValue(handle, out ManagedApp? app) ||
                    !IsSameWindow(handle, app) || NativeMethods.IsIconic(handle))
                    continue;

                bool wasVisible = NativeMethods.IsWindowVisible(handle);
                if (FitAppWindow(handle, GetPhysicalTileBounds(tile.Slot, destination), restore: true) && RevealApp(handle))
                {
                    // 이전에는 SW_HIDE였다가 다시 보일 때만 올렸다. 이제는 가려 둔(액자 뒤) 창이므로
                    // 액자보다 뒤에 있으면 언제든 액자 앞으로 올린다.
                    bool raise = !wasVisible || raiseWindows || WindowFinder.IsBehind(handle, OwnHandle);
                    WindowFinder.SetStacking(handle, Topmost, raise: raise);
                }
                else
                {
                    HideCompanion(handle, forceHide: true);
                    _tilePlaceholders[tile.Slot].Content = $"{destination.DisplayName}\n이 칸의 크기에 맞지 않습니다.";
                }
            }
        }
        finally
        {
            _syncingTiles = false;
        }
    }

    private bool IsCompanionWindow(IntPtr handle) =>
        handle != IntPtr.Zero && _nativeTiles.Values.Any(tile => tile.Handle == handle);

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
