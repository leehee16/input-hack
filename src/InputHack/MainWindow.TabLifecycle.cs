using System.Windows;

namespace InputHack;

public partial class MainWindow
{
    private bool CanCloseDestination(Destination destination) => !destination.IsEmpty &&
        (destination.IsWeb
            ? _webViews.ContainsKey(destination)
            : FindAppWindow(destination) is { } window && window.ProcessId != Environment.ProcessId);

    private void CloseDestination(Destination destination)
    {
        if (_closed || destination.IsEmpty || !_state.Destinations.Contains(destination))
            return;

        if (!destination.IsWeb)
        {
            if (FindAppWindow(destination) is not { } window || window.ProcessId == Environment.ProcessId ||
                NativeMethods.GetWindowThreadProcessId(window.Handle, out uint processId) == 0 ||
                processId != window.ProcessId)
                return;

            // 창이 저장 확인을 띄우거나 종료를 취소할 수 있으므로 실제 종료까지 연결을 유지한다.
            if (!NativeMethods.PostMessage(window.Handle, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero))
            {
                MessageBox.Show(this, "앱 창에 닫기 요청을 보내지 못했습니다.", Title,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        if (_requestedDestination == destination)
        {
            _activationVersion++;
            _requestedDestination = null;
        }

        if (destination.IsWeb && _webViews.TryGetValue(destination, out var view))
        {
            EndDestinationUsage(destination);
            DisposeWebView(destination, view);
            if (_active == destination)
            {
                if (!TryGetDisplayedSecondApp(out _))
                    _active = null;
                UpdateDestinationSelection();
                ShowPlaceholder(NoDestinationMessage);
                SyncFrameWindowPositions();
            }
            RefreshRunningStates();
        }
    }

    private void PruneClosedManagedApps()
    {
        foreach ((IntPtr handle, ManagedApp app) in _managedApps.ToArray())
        {
            if (!IsDisplayedAppHandle(handle) && !IsSameWindow(handle, app))
                RestoreApp(handle);
        }
    }
}
