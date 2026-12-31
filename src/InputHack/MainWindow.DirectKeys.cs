using System.Windows.Threading;

namespace InputHack;

public partial class MainWindow
{
    private readonly List<Destination> _runningDestinations = new();
    private DirectKeyboardHook? _directKeyHook;

    /// <summary>
    /// 숫자·Tab 강제 키(저수준 키보드 훅)를 켜거나 끈다. 켜지 않으면 훅을 아예 설치하지 않는다.
    /// 원하는 상태가 됐으면 true, 훅을 설치하지 못해 꺼진 채로 남았으면 false를 돌려준다.
    /// </summary>
    private async Task<bool> UpdateDirectKeysModeAsync(bool enabled)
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
                return false;

            if (!registered)
                RemoveDirectKeyHook();
        }
        else if (!enabled)
        {
            RemoveDirectKeyHook();
        }

        _state.DirectKeysEnabled = enabled && _directKeyHook is not null;
        UpdateDirectKeysButton();
        RefreshRunningStates();
        return _state.DirectKeysEnabled == enabled;
    }

    /// <summary>상단 버튼은 토글이 아니라 현재 상태 표시다. 누르면 단축키 설정 창이 열린다(ShortcutSettings_Click).</summary>
    private void UpdateDirectKeysButton()
    {
        DirectKeysButton.Content = _state.DirectKeysEnabled ? "숫자 · Tab 켜짐" : "숫자 · Tab 꺼짐";
        ApplyToggleColors(DirectKeysButton, _state.DirectKeysEnabled);
        DirectKeysButton.ToolTip = "숫자 · Tab 강제 키 상태 — 눌러서 단축키 설정 열기";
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
