using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace InputHack;

public partial class MainWindow
{
    private const string DestinationDragFormat = "InputHack.Destination";
    private Point _destinationDragStart;
    private Destination? _draggedDestination;
    private bool _openDraggedDestination;

    public static readonly DependencyProperty DropEdgeProperty = DependencyProperty.RegisterAttached(
        "DropEdge", typeof(string), typeof(MainWindow), new PropertyMetadata("None"));

    public static string GetDropEdge(DependencyObject element) => (string)element.GetValue(DropEdgeProperty);
    public static void SetDropEdge(DependencyObject element, string value) => element.SetValue(DropEdgeProperty, value);

    private void EnableDestinationReordering(Button button)
    {
        button.AllowDrop = true;
        button.PreviewMouseLeftButtonDown += (_, e) => _destinationDragStart = e.GetPosition(IconStack);
        button.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || !button.IsMouseCaptured ||
                _draggedDestination is not null || button.Tag is not Destination destination)
                return;

            Vector movement = e.GetPosition(IconStack) - _destinationDragStart;
            if (Math.Abs(movement.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(movement.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            e.Handled = true;
            _draggedDestination = destination;
            _openDraggedDestination = false;
            button.ReleaseMouseCapture();
            try
            {
                IncludedGroupDropZone.Visibility = IncludedDestinationsGrid.Children.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
                ExcludedGroupDropZone.Visibility = ExcludedDestinationsGrid.Children.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
                BottomGroupDropZone.Visibility = Visibility.Visible;
                FrameDropPopup.IsOpen = true;
                DragDrop.DoDragDrop(button, new DataObject(DestinationDragFormat, true), DragDropEffects.Move);
            }
            finally
            {
                FrameDropPopup.IsOpen = false;
                IncludedGroupDropZone.Visibility = Visibility.Collapsed;
                ExcludedGroupDropZone.Visibility = Visibility.Collapsed;
                BottomGroupDropZone.Visibility = Visibility.Collapsed;
                _draggedDestination = null;
                foreach (Button row in _sidebarRows.Values)
                    SetDropEdge(row, "None");
            }
            if (_openDraggedDestination)
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(async () => await ActivateAsync(destination)));
        };
        button.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false))
                return;
            bool canMove = _draggedDestination is { } source && button.Tag is Destination target &&
                source != target;
            e.Effects = canMove ? DragDropEffects.Move : DragDropEffects.None;
            SetDropEdge(button, canMove ? IsAfterCell(button, e) ? "Right" : "Left" : "None");
            e.Handled = true;
        };
        button.DragLeave += (_, _) => SetDropEdge(button, "None");
        button.Drop += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false))
                return;
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            if (_draggedDestination is { } source && button.Tag is Destination target &&
                MoveDestination(source, SidebarGroupLayout.GroupOf(target), target, IsAfterCell(button, e)))
                e.Effects = DragDropEffects.Move;
        };
    }

    private static bool IsAfterCell(Button button, DragEventArgs e) =>
        e.GetPosition(button).X >= button.ActualWidth / 2;

    private void TabTarget_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = IsDestinationDrag(e) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void SidebarGroup_Drop(object sender, DragEventArgs e)
    {
        SidebarGroup group = sender == IncludedGroupDropZone ? SidebarGroup.Top
            : sender == ExcludedGroupDropZone ? SidebarGroup.Middle : SidebarGroup.Bottom;
        bool moved = IsDestinationDrag(e) && _draggedDestination is { } source &&
            MoveDestination(source, group, anchor: null, after: true);
        e.Effects = moved ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void FrameTab_Drop(object sender, DragEventArgs e)
    {
        _openDraggedDestination = IsDestinationDrag(e);
        e.Effects = _openDraggedDestination ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private bool IsDestinationDrag(DragEventArgs e) =>
        _draggedDestination is not null && e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false);

    private bool IsBottomGroupBackground(DragEventArgs e)
    {
        if (!IsDestinationDrag(e) || !BottomSeparator.IsVisible)
            return false;

        Point point = e.GetPosition(SidebarScrollViewer);
        Point divider = BottomSeparator.TranslatePoint(new Point(), SidebarScrollViewer);
        return point.Y >= Math.Max(0, divider.Y) && SidebarViewportContains(point) &&
            SidebarTabAtViewportPoint(point) is null;
    }

    private bool MoveDestination(Destination source, SidebarGroup group, Destination? anchor, bool after)
    {
        if (!SidebarGroupLayout.Move(_state.Destinations, source, group, anchor, after))
            return false;
        SaveState();
        RebuildIcons();
        return true;
    }
}
