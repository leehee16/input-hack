using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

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
            bool canMove = _draggedDestination is not null && !ReferenceEquals(_draggedDestination, button.Tag) &&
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

    private bool MoveDestination(Destination source, Destination target, bool after)
    {
        var destinations = _state.Destinations;
        int from = destinations.IndexOf(source);
        int targetIndex = destinations.IndexOf(target);
        if (from < 0 || targetIndex < 0 || from == targetIndex)
            return false;

        int to = targetIndex + (after ? 1 : 0);
        if (from < to)
            to--;
        if (from == to)
            return false;

        UIElement row = IconStack.Children[from];
        destinations.RemoveAt(from);
        destinations.Insert(to, source);
        IconStack.Children.RemoveAt(from);
        IconStack.Children.Insert(to, row);
        SaveState();
        return true;
    }
}
