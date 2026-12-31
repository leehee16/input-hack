using System.Windows;
using System.Windows.Threading;

namespace InputHack;

public partial class MainWindow
{
    private readonly List<Destination> _runningDestinations = new();
    private DirectKeyboardHook? _directKeyHook;

    private async void DirectKeys_Click(object sender, RoutedEventArgs e)
    {
        await UpdateDirectKeysModeAsync(_directKeyHook is null);
        if (!_closed)
            SaveState();
    }

    private async Task UpdateDirectKeysModeAsync(bool enabled)
    {
        if (enabled && _directKeyHook is null)
        {
            DirectKeyboardHook? hook = null;
            hook = new DirectKeyboardHook(target =>
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(async () =>
                {
                    if (!_closed && ReferenceEquals(_directKeyHook, hook) && _state.DirectKeysEnabled &&
                        _state.Destinations.Contains(target))
                        await ActivateFromShortcutAsync(target);
                }));
            });
            _directKeyHook = hook;
            PublishDirectKeyTargets();
            bool registered = await hook.StartAsync();
            if (_closed || !ReferenceEquals(_directKeyHook, hook))
                return;

            if (!registered)
            {
                RemoveDirectKeyHook();
                MessageBox.Show(this, "숫자와 Tab 전환을 켜지 못했습니다.", Title,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        else if (!enabled)
        {
            RemoveDirectKeyHook();
        }

        _state.DirectKeysEnabled = _directKeyHook is not null;
        DirectKeysButton.Content = _state.DirectKeysEnabled ? "숫자 · Tab 켜짐" : "숫자 · Tab 꺼짐";
        ApplyToggleColors(DirectKeysButton, _state.DirectKeysEnabled);
        DirectKeysButton.ToolTip = "액자나 선택한 앱에서 숫자와 Tab을 창 전환에 사용합니다.";
        RefreshRunningStates();
    }

    private void RemoveDirectKeyHook()
    {
        _directKeyHook?.Dispose();
        _directKeyHook = null;
    }

    private void PublishDirectKeyTargets()
    {
        _directKeyHook?.Publish(new DirectKeyboardHook.Snapshot(
            _hotkeyWindow, _activeAppHandle, _nativeTiles.Values.Select(tile => tile.Handle).ToArray(),
            _runningDestinations.Take(10).ToArray(),
            _runningDestinations.Where(destination => destination.InTabGroup).ToArray(),
            _requestedDestination ?? _active));
    }

    private bool IsTabSequenceActive(long now) => _directKeyHook?.IsTabSequenceActive(now) == true;

    private void ResetTabSequence() => _directKeyHook?.ResetTabSequence();
}
