using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private readonly Dictionary<Destination, Button> _sidebarRows = new();
    private readonly List<Destination> _runningDestinations = new();
    private bool _sidebarHoverHooked;

    private void ArrangeSidebarChildren()
    {
        List<Destination> ordered = SidebarGroupLayout.Order(_state.Destinations);
        foreach (Destination destination in ordered)
        {
            var group = GetSidebarGroupGrid(SidebarGroupLayout.GroupOf(destination));
            group.Children.Add(_sidebarRows[destination]);
        }
        CycleSeparator.Visibility = BottomSeparator.Visibility = ordered.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
        HookSidebarHover();
    }

    private IEnumerable<Button> SidebarButtons() =>
        IncludedDestinationsGrid.Children.Cast<Button>()
            .Concat(ExcludedDestinationsGrid.Children.Cast<Button>())
            .Concat(BottomDestinationsGrid.Children.Cast<Button>());

    private UniformGrid GetSidebarGroupGrid(SidebarGroup group) => group switch
    {
        SidebarGroup.Top => IncludedDestinationsGrid,
        SidebarGroup.Middle => ExcludedDestinationsGrid,
        _ => BottomDestinationsGrid,
    };

    // WPF의 IsMouseOver가 스크롤 후 옛 항목에 남을 수 있어 실제 포인터 위치로 hover를 갱신한다.
    private void HookSidebarHover()
    {
        if (_sidebarHoverHooked)
            return;
        _sidebarHoverHooked = true;
        IconStack.MouseMove += (_, _) => RefreshSidebarHover();
        IconStack.MouseLeave += (_, _) => ApplySidebarHover(null);
        SidebarScrollViewer.ScrollChanged += (_, _) => RefreshSidebarHover();
    }

    private void RefreshSidebarHover()
    {
        if (_closed || PresentationSource.FromVisual(IconStack) is null)
            return;
        Point point = Mouse.GetPosition(SidebarScrollViewer);
        ApplySidebarHover(SidebarViewportContains(point) ? SidebarTabAtViewportPoint(point) : null);
    }

    private bool SidebarViewportContains(Point point) =>
        point.X >= 0 && point.Y >= 0 &&
        point.X < SidebarScrollViewer.ActualWidth && point.Y < SidebarScrollViewer.ActualHeight;

    private Button? SidebarTabAtViewportPoint(Point point)
    {
        for (DependencyObject? node = SidebarScrollViewer.InputHitTest(point) as DependencyObject;
             node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node)
                 : (node as FrameworkContentElement)?.Parent)
        {
            if (node is Button { Tag: Destination destination } button &&
                _sidebarRows.TryGetValue(destination, out Button? row) && ReferenceEquals(button, row))
                return button;
        }
        return null;
    }
    private void ApplySidebarHover(Button? hovered)
    {
        foreach (Button button in _sidebarRows.Values)
        {
            bool isHovered = ReferenceEquals(button, hovered);
            if (GetDestinationHover(button) != isHovered)
                SetDestinationHover(button, isHovered);
        }
    }
}
