using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private const string DestinationDragFormat = "InputHack.Destination";
    private Point _destinationDragStart;
    private Destination? _draggedDestination;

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
            button.ReleaseMouseCapture();
            try
            {
                DragDrop.DoDragDrop(button, new DataObject(DestinationDragFormat, true), DragDropEffects.Move);
            }
            finally
            {
                _draggedDestination = null;
                foreach (Button row in IconStack.Children.OfType<Button>())
                    SetDropEdge(row, "None");
            }
        };
        button.DragOver += (_, e) =>
        {
            bool canMove = _draggedDestination is { } source && button.Tag is Destination target &&
                CanReorder(source, target) &&
                e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false);
            e.Effects = canMove ? DragDropEffects.Move : DragDropEffects.None;
            SetDropEdge(button, canMove ? IsAfterRow(button, e) ? "Bottom" : "Top" : "None");
            e.Handled = true;
        };
        button.DragLeave += (_, _) => SetDropEdge(button, "None");
        button.Drop += (_, e) =>
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            if (_draggedDestination is { } source && button.Tag is Destination target &&
                e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false) &&
                MoveDestination(source, target, IsAfterRow(button, e)))
                e.Effects = DragDropEffects.Move;
        };
    }

    private static bool IsAfterRow(Button button, DragEventArgs e) =>
        e.GetPosition(button).Y >= button.ActualHeight / 2;

    private Border CreateTabGroupDivider()
    {
        var edge = (Brush)FindResource("EdgeBrush");
        var accent = (Brush)FindResource("AccentBrush");
        var divider = new Border
        {
            AllowDrop = true,
            Background = Brushes.Transparent,
            BorderBrush = edge,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(4, 5, 4, 6),
            Padding = new Thickness(0, 4, 0, 3),
            ToolTip = "선 위의 목적지만 Tab으로 전환합니다. 선 위나 아래로 끌어 그룹을 바꿀 수 있습니다.",
            Child = new TextBlock
            {
                Text = "Tab 전환 ↑",
                FontSize = 11,
                Foreground = (Brush)FindResource("MutedTextBrush"),
            },
        };
        divider.DragOver += (_, e) =>
        {
            bool canMove = _draggedDestination is not null &&
                e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false);
            e.Effects = canMove ? DragDropEffects.Move : DragDropEffects.None;
            divider.BorderBrush = canMove ? accent : edge;
            e.Handled = true;
        };
        divider.DragLeave += (_, _) => divider.BorderBrush = edge;
        divider.Drop += (_, e) =>
        {
            divider.BorderBrush = edge;
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            if (_draggedDestination is { } source &&
                e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false))
            {
                MoveToTabGroup(source, e.GetPosition(divider).Y < divider.ActualHeight / 2);
                e.Effects = DragDropEffects.Move;
            }
        };
        return divider;
    }

    private void MoveToTabGroup(Destination source, bool inTabGroup)
    {
        var destinations = _state.Destinations;
        if (!destinations.Remove(source))
            return;
        source.InTabGroup = inTabGroup;
        ResetTabSequence();
        destinations.Insert(destinations.Count(destination => destination.InTabGroup), source);
        SaveState();
        RebuildIcons();
    }

    private bool MoveDestination(Destination source, Destination target, bool after)
    {
        if (!CanReorder(source, target))
            return false;

        var destinations = _state.Destinations;
        int from = destinations.IndexOf(source);
        int targetIndex = destinations.IndexOf(target);
        if (from < 0 || targetIndex < 0 || from == targetIndex)
            return false;

        int to = targetIndex + (after ? 1 : 0);
        if (from < to)
            to--;
        if (from == to && source.InTabGroup == target.InTabGroup)
            return false;

        destinations.RemoveAt(from);
        bool changedGroup = source.InTabGroup != target.InTabGroup;
        source.InTabGroup = target.InTabGroup;
        destinations.Insert(to, source);
        if (changedGroup)
            ResetTabSequence();
        SaveState();
        RebuildIcons();
        return true;
    }

    private bool CanReorder(Destination source, Destination target) =>
        source.InTabGroup != target.InTabGroup;
}
