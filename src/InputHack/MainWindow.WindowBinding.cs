using System.Windows;

namespace InputHack;

public partial class MainWindow
{
    private readonly Dictionary<Destination, OpenWindow> _appBindings = new();
    private IReadOnlyList<OpenWindow> _openAppWindows = [];

    private void PruneAppBindings()
    {
        foreach ((Destination destination, OpenWindow window) in _appBindings.ToArray())
        {
            if (!WindowFinder.IsCurrentWindow(window))
                _appBindings.Remove(destination);
        }
    }

    private void RefreshAppBindings()
    {
        PruneAppBindings();
        Destination[] unbound = _state.Destinations
            .Where(destination => !destination.IsWeb && !destination.IsEmpty &&
                !_appBindings.ContainsKey(destination)).ToArray();
        Destination[] unboundSecond = _state.Destinations.Select(tab => tab.SecondWindow)
            .OfType<Destination>().Where(second => !_appBindings.ContainsKey(second)).ToArray();
        _openAppWindows = unbound.Length == 0 && unboundSecond.Length == 0
            ? [] : WindowFinder.ListOpenWindows(OwnHandle);
        var occupied = _appBindings.Values.Select(window => window.Handle).ToHashSet();
        foreach ((Destination second, OpenWindow window) in WindowMatcher.MatchExactTitles(unboundSecond, _openAppWindows, occupied))
        {
            if (WindowFinder.IsCurrentWindow(window))
            {
                _appBindings.Add(second, window);
                occupied.Add(window.Handle);
            }
        }
        var matches = WindowMatcher.MatchUnbound(unbound, _openAppWindows, occupied);
        foreach ((Destination destination, OpenWindow window) in matches)
        {
            if (WindowFinder.IsCurrentWindow(window))
                _appBindings.Add(destination, window);
        }
    }

    private OpenWindow? FindAppWindow(Destination destination)
    {
        if (_appBindings.TryGetValue(destination, out OpenWindow? window) && WindowFinder.IsCurrentWindow(window))
            return window;

        RefreshAppBindings();
        return _appBindings.GetValueOrDefault(destination);
    }

    private IReadOnlyList<OpenWindow> ListBindableWindows(Destination? destination = null)
    {
        RefreshAppBindings();
        var occupied = _appBindings.Where(binding => binding.Key != destination)
            .Select(binding => binding.Value.Handle).ToHashSet();
        return WindowFinder.ListOpenWindows(OwnHandle)
            .Where(window => !occupied.Contains(window.Handle))
            .OrderByDescending(window => string.Equals(window.ExePath, destination?.ExePath, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    private OpenWindow[] AvailableExecutableWindows(Destination destination)
    {
        var occupied = _appBindings.Where(binding => binding.Key != destination)
            .Select(binding => binding.Value.Handle).ToHashSet();
        return _openAppWindows.Where(window => WindowMatcher.UsesExecutable(destination, window) &&
            !occupied.Contains(window.Handle)).ToArray();
    }

    private bool HasExecutableWindow(Destination destination) =>
        _openAppWindows.Any(window => WindowMatcher.UsesExecutable(destination, window)) ||
        _appBindings.Values.Any(window => WindowMatcher.UsesExecutable(destination, window));

    private OpenWindow? SelectExecutableWindow(Destination destination)
    {
        var dialog = new RegisterWindow(() =>
        {
            RefreshAppBindings();
            return AvailableExecutableWindows(destination);
        }, destination)
        {
            Owner = this,
            Title = $"열린 창 선택 · {destination.DisplayName}",
        };
        return dialog.ShowDialog() == true ? dialog.SelectedWindow : null;
    }

    private bool CanBindWindow(Destination destination, OpenWindow window)
    {
        PruneAppBindings();
        if (WindowFinder.IsCurrentWindow(window) &&
            !_appBindings.Any(binding => binding.Key != destination && binding.Value.Handle == window.Handle))
            return true;

        MessageBox.Show(this, "이 창은 이미 연결되었거나 닫혔습니다. 열린 창을 다시 선택해 주세요.",
            Title, MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private async Task ReconnectAppWindowAsync(Destination destination)
    {
        var dialog = new RegisterWindow(() => ListBindableWindows(destination), destination) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.SelectedWindow is not { } window ||
            !CanBindWindow(destination, window))
            return;

        if (_requestedDestination == destination)
        {
            _activationVersion++;
            _requestedDestination = null;
        }
        foreach (IntPtr handle in _managedApps.Where(binding =>
                     binding.Value.Destination == destination && binding.Key != window.Handle)
                     .Select(binding => binding.Key).ToArray())
        {
            if (_activeAppHandle == handle)
            {
                _activeAppHandle = IntPtr.Zero;
                _appMinimizedWithHost = false;
            }
            RestoreApp(handle);
        }

        if (!string.Equals(destination.ExePath, window.ExePath, StringComparison.OrdinalIgnoreCase))
        {
            destination.ExePath = window.ExePath;
            destination.Arguments = "";
            destination.WorkingDirectory = null;
        }
        EndDestinationUsage(destination);
        destination.TabName ??= destination.Name;
        destination.Name = window.Title;
        destination.WindowTitle = window.Title;
        destination.TitleKey = window.Title;
        if (destination.GetPreviewSource() is null)
            destination.Preview = null;
        _appBindings[destination] = window;
        SaveState();
        RebuildIcons();
        await ActivateAsync(destination, allowLaunch: false);
    }
}
