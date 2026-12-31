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
    private const uint HotkeyModifiers = 0x0002 | 0x4000; // Ctrl, without repeat
    private const uint VkPeriod = 0xBE;
    private const uint VkComma = 0xBC;
    private nint _hotkeyWindow;
    private bool _nextHotkeyRegistered;
    private bool _previousHotkeyRegistered;

    private void InitializeDestinationShortcuts()
    {
        _hotkeyWindow = OwnHandle;
        _nextHotkeyRegistered = RegisterHotKey(_hotkeyWindow, NextDestinationHotkey, HotkeyModifiers, VkPeriod);
        _previousHotkeyRegistered = RegisterHotKey(_hotkeyWindow, PreviousDestinationHotkey, HotkeyModifiers, VkComma);
        if (!_nextHotkeyRegistered || !_previousHotkeyRegistered)
        {
            string shortcuts = !_nextHotkeyRegistered && !_previousHotkeyRegistered ? "Ctrl+, / Ctrl+."
                : !_nextHotkeyRegistered ? "Ctrl+." : "Ctrl+,";
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                if (!_closed)
                    MessageBox.Show(this, $"{shortcuts} 단축키를 등록하지 못했습니다. 다른 프로그램에서 사용 중일 수 있습니다.",
                        Title, MessageBoxButton.OK, MessageBoxImage.Information);
            });
        }
    }

    private void DisposeDestinationShortcuts()
    {
        if (_nextHotkeyRegistered)
            UnregisterHotKey(_hotkeyWindow, NextDestinationHotkey);
        if (_previousHotkeyRegistered)
            UnregisterHotKey(_hotkeyWindow, PreviousDestinationHotkey);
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
        var destinations = _state.Destinations;
        int count = destinations.Count;
        if (count == 0)
            return;

        Destination? selected = _requestedDestination ?? _active;
        int current = selected is null ? -1 : destinations.IndexOf(selected);
        int next = current < 0
            ? (direction > 0 ? 0 : count - 1)
            : (current + direction + count) % count;
        Destination target = destinations[next];
        Task activation = ActivateAsync(target);
        int version = _activationVersion;
        await activation;
        if (IsCurrentActivation(target, version) && _active == target)
            await FocusDestinationInputAsync(target, version);
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
