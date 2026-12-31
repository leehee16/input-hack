using System.Diagnostics;
using System.Windows;

namespace InputHack;

public partial class MainWindow
{
    private sealed class DestinationActivity
    {
        public long LastViewed { get; set; } = Stopwatch.GetTimestamp();
        public bool HasReply { get; set; }
    }

    private readonly Dictionary<Destination, DestinationActivity> _activity = new();

    private bool IsViewingDestination(Destination destination)
    {
        if (WindowState == WindowState.Minimized)
            return false;
        IntPtr foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return false;
        if (_nativeTiles.TryGetValue(destination, out var tile) && foreground == tile.Handle)
            return true;
        if (foreground == OwnHandle)
        {
            Destination? focused = _focusedWebTile;
            if (focused is not null && _webViews.TryGetValue(focused, out var browser) &&
                browser.IsVisible && browser.IsKeyboardFocusWithin)
                return focused == destination;
            return _active == destination;
        }
        return _active == destination && !destination.IsWeb && foreground == _activeAppHandle;
    }

    private bool UpdateDestinationActivity(Destination destination, bool running, bool viewing, long now)
    {
        var label = _activityLabels[destination];
        if (!running)
        {
            _activity.Remove(destination);
            label.Visibility = Visibility.Hidden;
            return false;
        }

        if (!_activity.TryGetValue(destination, out DestinationActivity? activity))
        {
            activity = new DestinationActivity { LastViewed = now };
            _activity.Add(destination, activity);
        }

        if (viewing)
        {
            activity.LastViewed = now;
            activity.HasReply = false;
        }

        TimeSpan elapsed = viewing ? TimeSpan.FromTicks(destination.ViewedTimeTicks)
            : Stopwatch.GetElapsedTime(activity.LastViewed, now);
        label.Text = FormatSidebarDuration(elapsed);
        label.ToolTip = viewing ? "누적 사용 시간" : "마지막으로 본 뒤 지난 시간";
        label.Visibility = Visibility.Visible;
        return activity.HasReply;
    }

    private static string FormatSidebarDuration(TimeSpan elapsed)
    {
        if (elapsed.TotalMinutes < 1)
            return "1분 미만";
        if (elapsed.TotalDays >= 1)
            return $"{elapsed.Days}일 {elapsed.Hours}시간";
        return elapsed.TotalHours >= 1
            ? $"{elapsed.Hours}시간 {elapsed.Minutes}분"
            : $"{elapsed.Minutes}분";
    }

    /// <summary>
    /// 목적지 아이콘에 확인할 알림(빨간 점)을 켜거나 끈다.
    /// 알림 감시(목적지별 영역의 변화가 멈추면 켜기)가 이 메서드를 호출한다.
    /// 보고 있는 목적지가 되면 UpdateDestinationActivity가 HasReply를 지운다.
    /// </summary>
    private void SetDestinationAttention(Destination destination, bool attention)
    {
        if (!_activity.TryGetValue(destination, out DestinationActivity? activity))
            return;
        activity.HasReply = attention;
        foreach (var button in IconStack.Children.OfType<System.Windows.Controls.Button>())
        {
            if (button.Tag == destination)
            {
                SetDestinationStatus(button, _runningDestinations.Contains(destination), attention);
                break;
            }
        }
    }
}
