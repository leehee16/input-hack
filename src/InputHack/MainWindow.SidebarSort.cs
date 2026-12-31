using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private readonly Dictionary<Destination, Button> _sidebarRows = new();
    private Border? _sidebarDivider;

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

    private void UpdateSidebarOrderAndNumbers()
    {
        bool orderChanged = ArrangeSidebarChildren();
        SyncRunningLabelsToDisplay();
        ApplyWheelLayout(centerActive: orderChanged);
    }

    /// <summary>
    /// 화면 표시 순서대로 _runningDestinations(숫자 키 1~9·0 과 Tab 전환 대상)와 번호 라벨을 다시 붙인다.
    /// 목록 순서가 바뀐 직후에도 라벨과 실제 전환 순서가 항상 표시 순서와 같도록 한다.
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
    /// 드래그 중이거나 10초 연속 Tab 전환 중에는 목록 순서를 고정한다(기존 규칙 유지).
    /// </summary>
    private bool ArrangeSidebarChildren()
    {
        EnsureSidebarChrome();
        if (!CanAutoArrangeSidebar())
        {
            EnsureSidebarChromeAttached();
            return false;
        }

        var running = _runningDestinations.ToHashSet();
        List<Destination> tabBase = OrderSidebarGroup(inTabGroup: true, running);
        List<Destination> excludedBase = OrderSidebarGroup(inTabGroup: false, running);
        var attention = new HashSet<Destination>();
        foreach ((Destination destination, DestinationActivity activity) in _activity)
        {
            if (activity.HasReply)
                attention.Add(destination);
        }

        List<Destination> ordered = SidebarWheelLayout.Arrange(tabBase, excludedBase, _active, attention);
        return ApplySidebarChildOrder(ordered);
    }

    private bool CanAutoArrangeSidebar() =>
        _draggedDestination is null &&
        Mouse.LeftButton != MouseButtonState.Pressed &&
        !IsTabSequenceActive(Environment.TickCount64);

    private List<Destination> OrderSidebarGroup(bool inTabGroup, HashSet<Destination> running) =>
        _state.Destinations
            .Where(destination => destination.InTabGroup == inTabGroup && _sidebarRows.ContainsKey(destination))
            .OrderByDescending(destination => running.Contains(destination))
            .ThenBy(destination => _activity.TryGetValue(destination, out DestinationActivity? activity)
                ? activity.LastViewed : long.MaxValue)
            .ToList();

    private bool ApplySidebarChildOrder(List<Destination> ordered)
    {
        bool changed = false;
        if (ordered.Count == 0)
        {
            if (_sidebarDivider is not null && ReferenceEquals(_sidebarDivider.Parent, IconStack))
            {
                IconStack.Children.Remove(_sidebarDivider);
                changed = true;
            }
            if (_excludedHeader is not null && ReferenceEquals(_excludedHeader.Parent, IconStack))
            {
                IconStack.Children.Remove(_excludedHeader);
                changed = true;
            }
            return changed;
        }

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
        if (!headerPlaced)
            desired.Add(_excludedHeader!);

        // 옛 구분선(Tab 전환 ↑)처럼 원하지 않는 자식을 먼저 치운다.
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

    /// <summary>순서를 바꾸지 못하는 동안에도 옛 구분선은 치우고 제외 헤더는 제자리에 둔다.</summary>
    private void EnsureSidebarChromeAttached()
    {
        if (_sidebarDivider is not null && ReferenceEquals(_sidebarDivider.Parent, IconStack))
            IconStack.Children.Remove(_sidebarDivider);

        if (_excludedHeader is null)
            return;
        if (_sidebarRows.Count == 0)
        {
            if (ReferenceEquals(_excludedHeader.Parent, IconStack))
                IconStack.Children.Remove(_excludedHeader);
            return;
        }
        if (ReferenceEquals(_excludedHeader.Parent, IconStack))
            return;

        int insertIndex = IconStack.Children.Count;
        for (int index = 0; index < IconStack.Children.Count; index++)
        {
            if (IconStack.Children[index] is Button { Tag: Destination destination } && !destination.InTabGroup)
            {
                insertIndex = index;
                break;
            }
        }
        IconStack.Children.Insert(insertIndex, _excludedHeader);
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
        SidebarScrollViewer.Loaded += (_, _) => RequestSidebarWheel(centerActive: true);
        SidebarScrollViewer.SizeChanged += (_, _) => RequestSidebarWheel(centerActive: true);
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
        Point point = Mouse.GetPosition(IconStack);
        if (point.X >= 0 && point.Y >= 0 && point.X <= IconStack.ActualWidth && point.Y <= IconStack.ActualHeight)
        {
            for (DependencyObject? node = IconStack.InputHitTest(point) as DependencyObject;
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

    private void RequestSidebarWheel(bool centerActive)
    {
        // Dispatcher.BeginInvoke로 미루지 않고 같은 동기 패스에서 기준점 여백·스크롤 오프셋까지
        // 바로 적용한다. 그래야 첫 프레임이나 제외 그룹 전환 직후에 평평한 리스트가 드러나지 않는다.
        if (_closed || _inSidebarLayout)
            return;
        ApplyWheelLayout(centerActive);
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
        _lastSidebarViewportWidth = viewportWidth;
        ApplyWheelLayout(centerActive: false);
    }

    private void ToggleExcludedGroup()
    {
        // 현재 탭이 제외 그룹에 있으면 그 탭이 숨지 않도록 접지 않는다.
        if (!_excludedCollapsed && _active is { InTabGroup: false })
            return;
        _excludedCollapsed = !_excludedCollapsed;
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
        if (_inSidebarLayout)
            return;
        EnsureSidebarChrome();

        if (_excludedHeader is not null && _sidebarRows.Count > 0 &&
            !ReferenceEquals(_excludedHeader.Parent, IconStack) && CanAutoArrangeSidebar())
        {
            ArrangeSidebarChildren();
        }
        UpdateExcludedHeader();

        var buttons = new List<Button>();
        var inTabGroup = new List<bool>();
        int activeIndex = -1;
        foreach (Button button in IconStack.Children.OfType<Button>())
        {
            if (button.Tag is not Destination destination)
                continue;
            if (ReferenceEquals(destination, _active))
                activeIndex = buttons.Count;
            buttons.Add(button);
            inTabGroup.Add(destination.InTabGroup);
        }

        bool changed = false;
        foreach (Button button in buttons)
        {
            var destination = (Destination)button.Tag;
            Visibility visibility = destination.InTabGroup || !_excludedCollapsed
                ? Visibility.Visible : Visibility.Collapsed;
            if (button.Visibility != visibility)
            {
                button.Visibility = visibility;
                changed = true;
            }
        }

        double viewportWidth = SidebarScrollViewer.ViewportWidth;
        _lastSidebarViewportWidth = viewportWidth;
        double rowWidth = viewportWidth > 1 ? Math.Max(80, Math.Floor(viewportWidth)) : 0;

        int focusIndex = SidebarWheelLayout.ResolveFocusIndex(inTabGroup, activeIndex);
        for (int index = 0; index < buttons.Count; index++)
        {
            Button button = buttons[index];
            int distance = focusIndex < 0 ? 0 : Math.Abs(index - focusIndex);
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
            if (rowWidth > 0 && (double.IsNaN(button.Width) || Math.Abs(button.Width - rowWidth) > 0.5))
            {
                button.Width = rowWidth;
                changed = true;
            }
        }

        if (!changed && !centerActive)
        {
            RefreshSidebarHover();
            return;
        }

        _inSidebarLayout = true;
        try
        {
            SidebarScrollViewer.UpdateLayout();
            SyncSidebarScrollCore();
        }
        finally
        {
            _inSidebarLayout = false;
        }
        // 스크롤바 표시 여부로 뷰포트 폭이 바뀌었을 수 있으니 기준 폭을 최신값으로 맞춰 둔다.
        _lastSidebarViewportWidth = SidebarScrollViewer.ViewportWidth;
        // 목록이 새 순서·스크롤 위치로 바뀐 뒤 포인터 아래 항목을 다시 찾아 hover 배경을 맞춘다.
        RefreshSidebarHover();
    }

    /// <summary>
    /// 휠 중심으로 삼을 버튼. 현재 탭이 보이면 그 버튼, 없으면 Tab 전환 그룹의 마지막 보이는 항목,
    /// 그것도 없으면 마지막 보이는 항목이다.
    /// </summary>
    private Button? FindWheelFocusButton()
    {
        if (_active is not null && _sidebarRows.TryGetValue(_active, out Button? activeButton) &&
            activeButton.Visibility == Visibility.Visible && ReferenceEquals(activeButton.Parent, IconStack))
            return activeButton;

        Button? lastTabButton = null;
        Button? lastVisibleButton = null;
        foreach (Button button in IconStack.Children.OfType<Button>())
        {
            if (button.Tag is not Destination destination || button.Visibility != Visibility.Visible)
                continue;
            lastVisibleButton = button;
            if (destination.InTabGroup)
                lastTabButton = button;
        }
        return lastTabButton ?? lastVisibleButton;
    }

    /// <summary>호출자가 _inSidebarLayout을 잡은 상태에서만 부른다.</summary>
    private void SyncSidebarScrollCore()
    {
        Button? focusButton = FindWheelFocusButton();
        if (focusButton is null || !ReferenceEquals(focusButton.Parent, IconStack))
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

        IconStack.UpdateLayout();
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
