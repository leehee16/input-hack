using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private sealed class DestinationActivity
    {
        public long LastViewed { get; set; } = Stopwatch.GetTimestamp();
        public bool IsViewing { get; set; }
        public long? LeftAt { get; set; }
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
        if (foreground == OwnHandle)
        {
            Destination? focused = _focusedWebDestination;
            if (focused is not null && _webViews.TryGetValue(focused, out var browser) &&
                browser.IsVisible && browser.IsKeyboardFocusWithin)
                return focused == destination;
            return _active == destination;
        }
        return _active == destination && !destination.IsWeb && foreground == _activeAppHandle;
    }

    private bool UpdateDestinationActivity(Destination destination, bool running, bool viewing, long now)
    {
        var (status, total) = _activityLabels[destination];
        if (!running)
        {
            _activity.Remove(destination);
            status.Visibility = Visibility.Hidden;
            total.Visibility = Visibility.Hidden;
            return false;
        }

        if (!_activity.TryGetValue(destination, out DestinationActivity? activity))
        {
            activity = new DestinationActivity { LastViewed = now };
            _activity.Add(destination, activity);
        }

        if (viewing || activity.IsViewing)
            activity.LastViewed = now;
        if (viewing)
            activity.HasReply = false;
        else if (activity.IsViewing)
            activity.LeftAt = now;
        activity.IsViewing = viewing;

        string statusDetail;
        string statusBrush;
        if (viewing)
        {
            long ticks = _viewedDestination == destination ? _viewingSession?.ViewedTimeTicks ?? 0 : 0;
            statusDetail = $"보는 중 {FormatSidebarDuration(TimeSpan.FromTicks(ticks), includeSeconds: true)}";
            status.Text = statusDetail;
            statusBrush = "RunningStatusBrush";
        }
        else if (activity.LeftAt is { } leftAt)
        {
            TimeSpan away = Stopwatch.GetElapsedTime(leftAt, now);
            statusDetail = $"떠난 지 {FormatSidebarDuration(away, includeSeconds: true)}";
            status.Text = $"떠난 지 {FormatSidebarDuration(away)}";
            statusBrush = "AttentionStatusBrush";
        }
        else
        {
            statusDetail = "이번 실행에서 본 기록 없음";
            status.Text = "아직 안 봄";
            statusBrush = "MutedTextBrush";
        }
        status.Foreground = (Brush)FindResource(statusBrush);

        TimeSpan accumulated = TimeSpan.FromTicks(Math.Max(0, destination.ViewedTimeTicks));
        total.Text = $"누적 {FormatSidebarDuration(accumulated)}";
        ((ToolTip)status.ToolTip).Content = statusDetail;
        ((ToolTip)total.ToolTip).Content = $"누적 {FormatSidebarDuration(accumulated, includeSeconds: true)}";
        status.Visibility = Visibility.Visible;
        total.Visibility = Visibility.Visible;
        return activity.HasReply;
    }

    private static string FormatSidebarDuration(TimeSpan elapsed, bool includeSeconds = false)
    {
        if (includeSeconds)
        {
            string seconds = $"{elapsed.Seconds}초";
            if (elapsed.TotalDays >= 1)
                return $"{elapsed.Days}일 {elapsed.Hours}시간 {elapsed.Minutes}분 {seconds}";
            if (elapsed.TotalHours >= 1)
                return $"{elapsed.Hours}시간 {elapsed.Minutes}분 {seconds}";
            return elapsed.TotalMinutes >= 1 ? $"{elapsed.Minutes}분 {seconds}" : seconds;
        }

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
        if (_sidebarRows.TryGetValue(destination, out var button))
            SetDestinationStatus(button, _runningDestinations.Contains(destination), attention);
    }
}
