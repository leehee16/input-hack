using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace InputHack;

public partial class MainWindow
{
    private const int NextDestinationHotkey = 1;
    private const int PreviousDestinationHotkey = 2;
    private const int WmHotkey = 0x0312;
    private nint _hotkeyWindow;
    private bool _nextHotkeyRegistered;
    private bool _previousHotkeyRegistered;

    private void InitializeDestinationShortcuts()
    {
        _hotkeyWindow = OwnHandle;
        _nextHotkeyRegistered = RegisterShortcut(NextDestinationHotkey, _state.NextShortcut);
        _previousHotkeyRegistered = RegisterShortcut(PreviousDestinationHotkey, _state.PreviousShortcut);
        if (!_nextHotkeyRegistered || !_previousHotkeyRegistered)
        {
            string shortcuts = !_nextHotkeyRegistered && !_previousHotkeyRegistered
                ? $"{_state.NextShortcut.DisplayText}, {_state.PreviousShortcut.DisplayText}"
                : !_nextHotkeyRegistered ? _state.NextShortcut.DisplayText : _state.PreviousShortcut.DisplayText;
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                if (!_closed)
                    MessageBox.Show(this, $"{shortcuts} 단축키를 등록하지 못했습니다. 다른 프로그램에서 사용 중일 수 있습니다.",
                        Title, MessageBoxButton.OK, MessageBoxImage.Information);
            });
        }
    }

    private bool RegisterShortcut(int id, ShortcutSetting shortcut) =>
        _hotkeyWindow != 0 && shortcut.IsValid &&
        RegisterHotKey(_hotkeyWindow, id, shortcut.HotkeyModifiers, shortcut.VirtualKey);

    private void DisposeDestinationShortcuts()
    {
        if (_nextHotkeyRegistered)
            UnregisterHotKey(_hotkeyWindow, NextDestinationHotkey);
        if (_previousHotkeyRegistered)
            UnregisterHotKey(_hotkeyWindow, PreviousDestinationHotkey);
        _nextHotkeyRegistered = false;
        _previousHotkeyRegistered = false;
    }

    private void RestoreShortcutRegistrations(ShortcutSetting next, ShortcutSetting previous)
    {
        _nextHotkeyRegistered = RegisterShortcut(NextDestinationHotkey, next);
        _previousHotkeyRegistered = RegisterShortcut(PreviousDestinationHotkey, previous);
    }

    /// <summary>
    /// 단축키 설정 창에서 저장할 때 부른다. 새 전환 키 등록을 적용하고,
    /// 실패하면 이전 등록으로 되돌린다. 성공하면 null, 실패하면 창에 보여 줄 이유를 돌려준다.
    /// </summary>
    private Task<string?> ApplyShortcutsAsync(ShortcutSetting next, ShortcutSetting previous)
    {
        if (!next.IsValid || !previous.IsValid)
            return Task.FromResult<string?>("단축키 조합이 올바르지 않습니다.");
        if (next.Matches(previous))
            return Task.FromResult<string?>("다음 목적지와 이전 목적지에는 다른 키를 지정해 주세요.");

        ShortcutSetting oldNext = _state.NextShortcut;
        ShortcutSetting oldPrevious = _state.PreviousShortcut;

        if (_hotkeyWindow == 0)
            _hotkeyWindow = OwnHandle;
        DisposeDestinationShortcuts();
        _nextHotkeyRegistered = RegisterShortcut(NextDestinationHotkey, next);
        _previousHotkeyRegistered = RegisterShortcut(PreviousDestinationHotkey, previous);
        if (!_nextHotkeyRegistered || !_previousHotkeyRegistered)
        {
            string failed = !_nextHotkeyRegistered && !_previousHotkeyRegistered
                ? $"{next.DisplayText}, {previous.DisplayText}"
                : !_nextHotkeyRegistered ? next.DisplayText : previous.DisplayText;
            DisposeDestinationShortcuts();
            RestoreShortcutRegistrations(oldNext, oldPrevious);
            return Task.FromResult<string?>($"{failed} 단축키를 등록하지 못했습니다. 다른 프로그램에서 사용 중일 수 있습니다.");
        }

        _state.NextShortcut = next.Clone();
        _state.PreviousShortcut = previous.Clone();
        SaveState();
        return Task.FromResult<string?>(null);
    }

    private void ShortcutSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton.ContextMenu.IsOpen = false;
        var dialog = new ShortcutSettingsWindow(_state.NextShortcut, _state.PreviousShortcut,
            ApplyShortcutsAsync) { Owner = this };
        dialog.ShowDialog();
        RefreshRunningStates();
    }

    private bool HandleDestinationHotkey(nint hotkey)
    {
        if (_closed || (hotkey != NextDestinationHotkey && hotkey != PreviousDestinationHotkey))
            return false;

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(async () =>
        {
            if (_closed || ComponentDispatcher.IsThreadModal || _state.Destinations.Count == 0)
                return;
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            await CycleDestinationAsync(hotkey == NextDestinationHotkey ? 1 : -1);
        }));
        return true;
    }

    private async Task CycleDestinationAsync(int direction)
    {
        // 화면 순서가 아니라 마지막으로 본 시각으로 고른다 — 현재 탭이 맨 아래에 놓여도
        // 다음은 가장 오래 안 본 탭으로 가 실행 중인 탭 전체를 한 바퀴 돈다(두 탭 핑퐁 방지).
        var lastViewed = new Dictionary<Destination, long>(_activity.Count);
        foreach ((Destination destination, DestinationActivity activity) in _activity)
            lastViewed[destination] = activity.LastViewed;
        Destination? target = DestinationCycle.NextTarget(
            _runningDestinations, _requestedDestination ?? _active, direction, lastViewed);
        if (target is null)
            return;
        await ActivateFromShortcutAsync(target);
    }

    private Task ActivateFromShortcutAsync(Destination target) => ActivateAsync(target, allowLaunch: false);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
