using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private readonly Dictionary<Destination, Button> _sidebarRows = new();
    private Destination? _tabOrderAnchor;
    private Destination? _excludedOrderAnchor;

    // 제외 그룹 접기/펴기. 기본값은 펼침(기존 사용자 혼란 방지).
    private bool _excludedCollapsed;
    private Border? _excludedHeader;
    private TextBlock? _excludedHeaderText;
    private Border? _excludedAlertDot;
    private TextBlock? _excludedAlertCount;

    private bool _sidebarWheelHooked;
    private bool _sidebarHoverHooked;
    private bool _inSidebarLayout;
    private double _lastSidebarViewportWidth;

    private void UpdateSidebarOrderAndNumbers(bool centerActive = false)
    {
        EnsureSidebarChrome();
        bool orderChanged = ArrangeSidebarChildren();
        SyncRunningLabelsToDisplay();
        PublishDirectKeyTargets();
        ApplyWheelLayout(centerActive || orderChanged);
    }

    /// <summary>
    /// 화면 순서대로 번호와 전환 대상을 갱신한다. 연속 Tab의 순환 순서는 키보드 훅에서 유지한다.
    /// </summary>
    private void SyncRunningLabelsToDisplay()
    {
        var running = _runningDestinations.ToHashSet();
        _runningDestinations.Clear();
        foreach (Button row in IconStack.Children.OfType<Button>())
        {
            if (row.Tag is not Destination destination)
                continue;
            bool isRunning = running.Contains(destination);
            if (isRunning)
                _runningDestinations.Add(destination);
            TextBlock label = _keyLabels[destination];
            label.Text = isRunning && _runningDestinations.Count <= 10
                ? (_runningDestinations.Count % 10).ToString() : "";
            label.Opacity = _state.DirectKeysEnabled ? 1 : 0.45;
        }
    }

    /// <summary>
    /// 현재 목적지·실행 상태·빨간 점을 기준으로 사이드바 표시 순서를 다시 계산해 자식을 배치한다.
    /// 누르고 있는 버튼이나 드래그 대상이 갑자기 움직이지 않도록 조작 중에는 행 순서를 유지한다.
    /// </summary>
    private bool ArrangeSidebarChildren()
    {
        if (_draggedDestination is not null ||
            Mouse.Captured is Button { Tag: Destination } pressed && ReferenceEquals(pressed.Parent, IconStack))
            return ApplySidebarChildOrder(IconStack.Children.OfType<Button>()
                .Select(button => (Destination)button.Tag).ToList());

        var running = _runningDestinations.ToHashSet();
        List<Destination> tabBase = OrderSidebarGroup(inTabGroup: true, running);
        List<Destination> excludedBase = OrderSidebarGroup(inTabGroup: false, running);
        var attention = _activity.Where(pair => pair.Value.HasReply).Select(pair => pair.Key).ToHashSet();

        if (_tabOrderAnchor is not { InTabGroup: true } || !_sidebarRows.ContainsKey(_tabOrderAnchor))
            _tabOrderAnchor = null;
        if (_excludedOrderAnchor is not { InTabGroup: false } || !_sidebarRows.ContainsKey(_excludedOrderAnchor))
            _excludedOrderAnchor = null;
        if (_active is { InTabGroup: true })
            _tabOrderAnchor = _active;
        else if (_active is not null)
            _excludedOrderAnchor = _active;

        List<Destination> ordered = SidebarWheelLayout.Arrange(
            tabBase, excludedBase, _tabOrderAnchor, _excludedOrderAnchor, attention);
        return ApplySidebarChildOrder(ordered);
    }

    private List<Destination> OrderSidebarGroup(bool inTabGroup, HashSet<Destination> running)
    {
        var lastViewed = new Dictionary<Destination, long>(_activity.Count);
        foreach ((Destination destination, DestinationActivity activity) in _activity)
            lastViewed[destination] = activity.LastViewed;
        return SidebarWheelLayout.OrderGroup(
            _state.Destinations.Where(destination => _sidebarRows.ContainsKey(destination)),
            inTabGroup, running, lastViewed);
    }

    private bool ApplySidebarChildOrder(List<Destination> ordered)
    {
        var desired = new List<UIElement>(ordered.Count + 1);
        bool headerPlaced = false;
        foreach (Destination destination in ordered)
        {
            if (!headerPlaced && !destination.InTabGroup)
            {
                desired.Add(_excludedHeader!);
                headerPlaced = true;
            }
            desired.Add(_sidebarRows[destination]);
        }
        if (!headerPlaced && ordered.Count > 0)
            desired.Add(_excludedHeader!);

        bool changed = false;
        for (int index = IconStack.Children.Count - 1; index >= 0; index--)
        {
            if (!desired.Contains(IconStack.Children[index]))
            {
                IconStack.Children.RemoveAt(index);
                changed = true;
            }
        }
        for (int index = 0; index < desired.Count; index++)
        {
            if (index < IconStack.Children.Count && ReferenceEquals(IconStack.Children[index], desired[index]))
                continue;
            IconStack.Children.Remove(desired[index]);
            IconStack.Children.Insert(Math.Min(index, IconStack.Children.Count), desired[index]);
            changed = true;
        }
        return changed;
    }

    private void EnsureSidebarChrome()
    {
        if (_excludedHeader is null)
        {
            _excludedHeaderText = new TextBlock
            {
                FontSize = 11,
                Foreground = (Brush)FindResource("MutedTextBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            _excludedAlertDot = new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = (Brush)FindResource("AttentionStatusBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                Visibility = Visibility.Collapsed,
            };
            _excludedAlertCount = new TextBlock
            {
                FontSize = 10,
                Foreground = (Brush)FindResource("AttentionStatusBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(3, 0, 0, 0),
                Visibility = Visibility.Collapsed,
            };
            var headerRow = new StackPanel { Orientation = Orientation.Horizontal };
            headerRow.Children.Add(_excludedHeaderText);
            headerRow.Children.Add(_excludedAlertDot);
            headerRow.Children.Add(_excludedAlertCount);

            var header = new Border
            {
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(4, 2, 4, 4),
                Child = headerRow,
                ToolTip = "클릭해서 제외 목록을 접기/펴기 · 여기로 끌어 제외 그룹으로 옮기기",
                AllowDrop = true,
            };
            header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState != MouseButtonState.Pressed)
                    return;
                ToggleExcludedGroup();
                e.Handled = true;
            };
            header.DragOver += (_, e) =>
            {
                bool canMove = _draggedDestination is { InTabGroup: true } &&
                    e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false);
                e.Effects = canMove ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            header.Drop += (_, e) =>
            {
                e.Handled = true;
                e.Effects = DragDropEffects.None;
                if (_draggedDestination is { InTabGroup: true } source &&
                    e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false))
                {
                    MoveToTabGroup(source, false);
                    e.Effects = DragDropEffects.Move;
                }
            };
            _excludedHeader = header;
        }
        HookSidebarWheel();
        HookSidebarHover();
    }

    private void HookSidebarWheel()
    {
        if (_sidebarWheelHooked || SidebarScrollViewer is null)
            return;
        _sidebarWheelHooked = true;
        SidebarScrollViewer.Loaded += (_, _) => ApplyWheelLayout(centerActive: true);
        SidebarScrollViewer.SizeChanged += (_, _) => ApplyWheelLayout(centerActive: true);
        SidebarScrollViewer.ScrollChanged += (_, _) => OnSidebarScrollChanged();
    }

    /// <summary>
    /// 사이드바 hover 배경은 WPF의 IsMouseOver 대신 직접 관리한다(#46). 목록이 재배치·스크롤돼
    /// 마우스 아래 항목이 바뀌어도 IsMouseOver는 옛 항목에 true로 남아, 선택된 현재 탭과
    /// 상관없는 줄에 hover 배경 상자가 동시에 보였다. MouseMove·MouseLeave와 목록을 다시
    /// 배치·스크롤할 때마다 포인터 위치를 다시 조사해 실제로 가리키는 항목 한 곳에만 켠다.
    /// </summary>
    private void HookSidebarHover()
    {
        if (_sidebarHoverHooked)
            return;
        _sidebarHoverHooked = true;
        IconStack.MouseMove += (_, _) => RefreshSidebarHover();
        IconStack.MouseLeave += (_, _) => ApplySidebarHover(null);
    }

    /// <summary>지금 마우스 포인터 아래에 있는 사이드바 항목에만 hover 배경을 켠다.</summary>
    private void RefreshSidebarHover()
    {
        if (_closed || PresentationSource.FromVisual(IconStack) is null)
            return;
        Button? hovered = null;
        Point point = Mouse.GetPosition(SidebarScrollViewer);
        if (point.X >= 0 && point.Y >= 0 &&
            point.X < SidebarScrollViewer.ActualWidth && point.Y < SidebarScrollViewer.ActualHeight)
        {
            for (DependencyObject? node = SidebarScrollViewer.InputHitTest(point) as DependencyObject;
                 node is not null; node = VisualTreeHelper.GetParent(node))
            {
                if (node is Button { Tag: Destination } button && ReferenceEquals(button.Parent, IconStack))
                {
                    hovered = button;
                    break;
                }
            }
        }
        ApplySidebarHover(hovered);
    }

    private void ApplySidebarHover(Button? hovered)
    {
        foreach (Button button in IconStack.Children.OfType<Button>())
        {
            bool isHovered = ReferenceEquals(button, hovered);
            if (GetDestinationHover(button) != isHovered)
                SetDestinationHover(button, isHovered);
        }
    }

    private void OnSidebarScrollChanged()
    {
        if (_inSidebarLayout)
            return;
        // 휠 스크롤 등으로 목록이 마우스 아래에서 움직이면 hover 배경도 실제 위치로 다시 맞춘다.
        RefreshSidebarHover();
        double viewportWidth = SidebarScrollViewer.ViewportWidth;
        if (Math.Abs(viewportWidth - _lastSidebarViewportWidth) <= 0.5)
            return;
        ApplyWheelLayout(centerActive: false);
    }

    private void ToggleExcludedGroup()
    {
        bool collapsed = SidebarWheelLayout.ResolveExcludedCollapsed(!_excludedCollapsed, _active);
        if (_excludedCollapsed == collapsed)
            return;
        _excludedCollapsed = collapsed;
        ApplyWheelLayout(centerActive: true);
    }

    private void UpdateExcludedHeader()
    {
        if (_excludedHeaderText is null)
            return;
        int total = 0;
        int alerts = 0;
        foreach (Destination destination in _state.Destinations)
        {
            if (destination.InTabGroup)
                continue;
            total++;
            if (_activity.TryGetValue(destination, out DestinationActivity? activity) && activity.HasReply)
                alerts++;
        }
        _excludedHeaderText.Text = $"{(_excludedCollapsed ? "▸" : "▾")} 제외 · {total}";
        Visibility indicator = alerts > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_excludedAlertDot is not null)
            _excludedAlertDot.Visibility = indicator;
        if (_excludedAlertCount is not null)
        {
            _excludedAlertCount.Text = alerts.ToString();
            _excludedAlertCount.Visibility = indicator;
        }
    }

    /// <summary>
    /// 현재 탭을 기준점(뷰포트 세로 72%, 배율 1.00·불투명도 1.00)으로 두고 거리별 배율·불투명도를 적용한 뒤
    /// 스크롤을 현재 탭이 기준점에 오도록 맞춘다. 마우스 hover로는 이 함수를 부르지 않는다.
    /// 현재 탭이 없을 때(초기 로딩 등)는 Tab 전환 그룹의 마지막 항목을 기준으로 삼아
    /// 평평한 리스트가 보이지 않게 한다.
    /// </summary>
    private void ApplyWheelLayout(bool centerActive)
    {
        if (_closed || _inSidebarLayout)
            return;

        _excludedCollapsed = SidebarWheelLayout.ResolveExcludedCollapsed(_excludedCollapsed, _active);
        UpdateExcludedHeader();

        var buttons = new List<Button>();
        var destinations = new List<Destination>();
        bool changed = false;
        foreach (Button button in IconStack.Children.OfType<Button>())
        {
            if (button.Tag is not Destination destination)
                continue;
            Visibility visibility = SidebarWheelLayout.IsVisible(destination, _excludedCollapsed)
                ? Visibility.Visible : Visibility.Collapsed;
            if (button.Visibility != visibility)
            {
                button.Visibility = visibility;
                changed = true;
            }
            if (visibility == Visibility.Visible)
            {
                buttons.Add(button);
                destinations.Add(destination);
            }
        }

        int focusIndex = SidebarWheelLayout.ResolveFocusIndex(destinations, _active);
        for (int index = 0; index < buttons.Count; index++)
        {
            Button button = buttons[index];
            int distance = Math.Abs(index - focusIndex);
            SidebarWheelLayout.WheelLook look = SidebarWheelLayout.LookForDistance(distance);
            if (button.LayoutTransform is not ScaleTransform scale)
            {
                scale = new ScaleTransform(look.Scale, look.Scale);
                button.LayoutTransform = scale;
                changed = true;
            }
            else if (Math.Abs(scale.ScaleX - look.Scale) > 0.0005 || Math.Abs(scale.ScaleY - look.Scale) > 0.0005)
            {
                scale.ScaleX = look.Scale;
                scale.ScaleY = look.Scale;
                changed = true;
            }
            if (Math.Abs(button.Opacity - look.Opacity) > 0.0005)
            {
                button.Opacity = look.Opacity;
                changed = true;
            }
        }
        changed |= UpdateSidebarRowWidths(buttons);

        if (!changed && !centerActive)
        {
            RefreshSidebarHover();
            return;
        }

        _inSidebarLayout = true;
        try
        {
            Button? focusButton = focusIndex >= 0 ? buttons[focusIndex] : null;
            SidebarScrollViewer.UpdateLayout();
            SyncSidebarScrollCore(focusButton);
            // 그룹을 접거나 펼쳐 스크롤바가 바뀌면 같은 배치에서 행 너비도 다시 맞춘다.
            if (UpdateSidebarRowWidths(buttons))
            {
                SidebarScrollViewer.UpdateLayout();
                SyncSidebarScrollCore(focusButton);
            }
        }
        finally
        {
            _inSidebarLayout = false;
        }
        // 목록이 새 순서·스크롤 위치로 바뀐 뒤 포인터 아래 항목을 다시 찾아 hover 배경을 맞춘다.
        RefreshSidebarHover();
    }

    private bool UpdateSidebarRowWidths(List<Button> buttons)
    {
        _lastSidebarViewportWidth = SidebarScrollViewer.ViewportWidth;
        if (!(_lastSidebarViewportWidth > 1))
            return false;

        double width = Math.Max(80, Math.Floor(_lastSidebarViewportWidth));
        bool changed = false;
        foreach (Button button in buttons)
        {
            if (!double.IsNaN(button.Width) && Math.Abs(button.Width - width) <= 0.5)
                continue;
            button.Width = width;
            changed = true;
        }
        return changed;
    }

    /// <summary>호출자가 _inSidebarLayout을 잡은 상태에서만 부른다.</summary>
    private void SyncSidebarScrollCore(Button? focusButton)
    {
        if (focusButton is null)
        {
            if (Math.Abs(IconStack.Margin.Top) > 0.5 || Math.Abs(IconStack.Margin.Bottom) > 0.5)
            {
                IconStack.Margin = new Thickness(0);
                SidebarScrollViewer.UpdateLayout();
            }
            if (Math.Abs(SidebarScrollViewer.VerticalOffset) > 0.5)
                SidebarScrollViewer.ScrollToVerticalOffset(0);
            return;
        }

        double viewportHeight = SidebarScrollViewer.ViewportHeight;
        if (!(viewportHeight > 1))
            return;

        Rect bounds = focusButton.TransformToAncestor(IconStack)
            .TransformBounds(new Rect(0, 0, focusButton.ActualWidth, focusButton.ActualHeight));
        double totalHeight = IconStack.ActualHeight;
        double above = Math.Max(0, bounds.Top);
        double below = Math.Max(0, totalHeight - bounds.Bottom);
        (double topPad, double bottomPad) = SidebarWheelLayout.ComputeAnchorPads(
            viewportHeight, above, bounds.Height, below);

        Thickness margin = IconStack.Margin;
        if (Math.Abs(margin.Top - topPad) > 0.5 || Math.Abs(margin.Bottom - bottomPad) > 0.5)
        {
            IconStack.Margin = new Thickness(margin.Left, topPad, margin.Right, bottomPad);
            SidebarScrollViewer.UpdateLayout();
        }

        double maxOffset = Math.Max(0, SidebarScrollViewer.ScrollableHeight);
        double target = SidebarWheelLayout.ComputeScrollOffset(
            viewportHeight, topPad + bounds.Top, bounds.Height, maxOffset);
        if (Math.Abs(SidebarScrollViewer.VerticalOffset - target) > 0.5)
        {
            SidebarScrollViewer.ScrollToVerticalOffset(target);
            // 옮긴 스크롤 위치까지 반영된 뒤에 hover 조사(RefreshSidebarHover)가 이뤄지게 한다.
            SidebarScrollViewer.UpdateLayout();
        }
    }
}
