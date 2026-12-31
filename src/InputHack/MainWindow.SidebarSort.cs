using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private readonly Dictionary<Destination, Button> _sidebarRows = new();
    private Destination? _orderAnchor;
    /// <summary>순환 대상 아래에 한 개만 놓는 얇은 1px 가로 구분선.</summary>
    private Border? _cycleSeparator;

    /// <summary>지금 실행 중인 목적지. 매 갱신 때 화면 표시 순서대로 다시 채운다(다음/이전 단축키의 후보).</summary>
    private readonly List<Destination> _runningDestinations = new();

    private bool _sidebarWheelHooked;
    private bool _sidebarHoverHooked;
    private bool _inSidebarLayout;
    private double _lastSidebarViewportWidth;

    private void UpdateSidebarOrderAndNumbers(bool centerActive = false)
    {
        EnsureSidebarHooks();
        bool orderChanged = ArrangeSidebarChildren();
        SyncRunningOrderToDisplay();
        ApplyWheelLayout(centerActive || orderChanged);
    }

    /// <summary>
    /// 화면 순서대로 실행 중인 목적지 목록(<see cref="_runningDestinations"/>)을 갱신한다.
    /// 다음/이전 단축키는 이 중에서 마지막으로 본 시각(LastViewed)으로 대상을 고른다.
    /// </summary>
    private void SyncRunningOrderToDisplay()
    {
        var running = _runningDestinations.ToHashSet();
        _runningDestinations.Clear();
        foreach (Button row in IconStack.Children.OfType<Button>())
        {
            if (row.Tag is Destination destination && running.Contains(destination))
                _runningDestinations.Add(destination);
        }
    }

    /// <summary>
    /// 현재 목적지·실행 상태를 기준으로 사이드바 표시 순서를 다시 계산해 자식을 배치한다.
    /// 위 → 아래: 실행 중인 목적지는 최근에 본 순서(내림차순) → 현재 목적지(맨 아래, 72% 기준점) → 미실행.
    /// 알림(빨간 점)은 순서를 바꾸지 않는다.
    /// 누르고 있는 버튼이나 드래그 대상이 갑자기 움직이지 않도록 조작 중에는 행 순서를 유지한다.
    /// </summary>
    private bool ArrangeSidebarChildren()
    {
        if (_draggedDestination is not null ||
            Mouse.Captured is Button { Tag: Destination } pressed && ReferenceEquals(pressed.Parent, IconStack))
            return ApplySidebarChildOrder(IconStack.Children.OfType<Button>()
                .Select(button => (Destination)button.Tag).ToList());

        var running = _runningDestinations.ToHashSet();
        List<Destination> baseOrder = OrderSidebar(running);

        // 기준점은 순환 대상(InCycle) 탭에만 적용한다. 구분선 아래 탭을 보고 있어도 위쪽 순서와
        // 기준점을 건드리지 않는다.
        if (_orderAnchor is not null &&
            (!_orderAnchor.InCycle || !_sidebarRows.ContainsKey(_orderAnchor)))
            _orderAnchor = null;
        if (_active is not null && _active.InCycle && _sidebarRows.ContainsKey(_active))
            _orderAnchor = _active;

        List<Destination> ordered = SidebarWheelLayout.Arrange(baseOrder, _orderAnchor);
        return ApplySidebarChildOrder(ordered);
    }

    private List<Destination> OrderSidebar(HashSet<Destination> running)
    {
        var lastViewed = new Dictionary<Destination, long>(_activity.Count);
        foreach ((Destination destination, DestinationActivity activity) in _activity)
            lastViewed[destination] = activity.LastViewed;
        return SidebarWheelLayout.Order(
            _state.Destinations.Where(destination => _sidebarRows.ContainsKey(destination)),
            running, lastViewed);
    }

    private bool ApplySidebarChildOrder(List<Destination> ordered)
    {
        var desired = new List<UIElement>(ordered.Count + 1);
        int separatorIndex = SidebarWheelLayout.SeparatorIndex(ordered);
        for (int index = 0; index < ordered.Count; index++)
        {
            if (index == separatorIndex)
                desired.Add(GetCycleSeparator());
            desired.Add(_sidebarRows[ordered[index]]);
        }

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

    /// <summary>순환 대상과 순환에서 뺀 항목 사이에 놓는 얇은 1px 가로 구분선. 글자·클릭·접기는 없다.</summary>
    private Border GetCycleSeparator()
    {
        _cycleSeparator ??= new Border
        {
            Height = 1,
            Margin = new Thickness(10, 7, 10, 8),
            Background = (Brush)FindResource("EdgeBrush"),
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
        };
        return _cycleSeparator;
    }

    private void EnsureSidebarHooks()
    {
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

    /// <summary>
    /// 현재 탭을 기준점(뷰포트 세로 72%)에 두고 모든 탭을 같은 크기·불투명도(1.00)로 보이게 한 뒤
    /// 스크롤을 현재 탭이 기준점에 오도록 맞춘다. 마우스 hover로는 이 함수를 부르지 않는다.
    /// 현재 탭이 없을 때(초기 로딩 등)는 목록의 마지막 항목을 기준으로 삼는다.
    /// </summary>
    private void ApplyWheelLayout(bool centerActive)
    {
        if (_closed || _inSidebarLayout)
            return;

        var buttons = new List<Button>();
        var destinations = new List<Destination>();
        bool changed = false;
        foreach (Button button in IconStack.Children.OfType<Button>())
        {
            if (button.Tag is not Destination destination)
                continue;
            buttons.Add(button);
            destinations.Add(destination);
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
            // 스크롤바가 바뀌면 같은 배치에서 행 너비도 다시 맞춘다.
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
