using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace InputHack;

public partial class MainWindow
{
    private readonly Dictionary<Destination, Button> _sidebarRows = new();
    private UIElement? _sidebarDivider;

    private void UpdateSidebarOrderAndNumbers()
    {
        var running = _runningDestinations.ToHashSet();
        if (_sidebarDivider is not null && _draggedDestination is null &&
            Mouse.LeftButton != MouseButtonState.Pressed && !IsTabSequenceActive(Environment.TickCount64))
        {
            var ordered = _state.Destinations
                .OrderByDescending(destination => destination.InTabGroup)
                .ThenByDescending(running.Contains)
                .ThenBy(destination => _activity.TryGetValue(destination, out var activity)
                    ? activity.LastViewed : long.MaxValue)
                .ToList();
            int dividerIndex = ordered.Count(destination => destination.InTabGroup);

            for (int index = 0; index <= ordered.Count; index++)
            {
                UIElement item = index == dividerIndex ? _sidebarDivider
                    : _sidebarRows[ordered[index < dividerIndex ? index : index - 1]];
                if (ReferenceEquals(IconStack.Children[index], item))
                    continue;
                IconStack.Children.Remove(item);
                IconStack.Children.Insert(index, item);
            }
        }

        _runningDestinations.Clear();
        foreach (Button row in IconStack.Children.OfType<Button>())
        {
            var destination = (Destination)row.Tag;
            bool isRunning = running.Contains(destination);
            if (isRunning)
                _runningDestinations.Add(destination);
            TextBlock label = _keyLabels[destination];
            label.Text = isRunning && _runningDestinations.Count <= 10
                ? (_runningDestinations.Count % 10).ToString() : "";
            label.Opacity = _state.DirectKeysEnabled ? 1 : 0.45;
        }
    }
}
