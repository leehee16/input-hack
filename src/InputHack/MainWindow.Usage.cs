using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private Destination? _viewedDestination;
    private UsageSession? _viewingSession;
    private long _usageSampleAt = Stopwatch.GetTimestamp();
    private long _lastUsageSaveAttempt = Stopwatch.GetTimestamp();
    private bool _usageChanged;

    private void SetViewedDestination(Destination? destination)
    {
        if (_viewedDestination == destination)
            return;
        _viewedDestination = destination;
        _viewingSession = null;
    }

    private void AccumulateViewedTime(long now)
    {
        TimeSpan elapsed = Stopwatch.GetElapsedTime(_usageSampleAt, now);
        _usageSampleAt = now;

        // Split a session after sleep or a stalled dispatcher. Time spent away
        // from the app during that gap cannot reliably be attributed to a window.
        if (elapsed > TimeSpan.FromSeconds(3))
        {
            _viewingSession = null;
            return;
        }
        if (_viewedDestination is not { } destination || elapsed <= TimeSpan.Zero)
            return;

        DateTimeOffset ended = DateTimeOffset.UtcNow;
        if (_viewingSession is null)
        {
            _viewingSession = new UsageSession
            {
                DestinationName = destination.DisplayName,
                StartedAt = ended - elapsed,
            };
            _state.UsageLog.Add(_viewingSession);
        }

        _viewingSession.EndedAt = ended;
        _viewingSession.ViewedTimeTicks += elapsed.Ticks;
        long total = Math.Max(0, destination.ViewedTimeTicks);
        destination.ViewedTimeTicks = total + Math.Min(elapsed.Ticks, long.MaxValue - total);
        _usageChanged = true;
    }

    private void SaveUsageIfDue(long now)
    {
        if (!_usageChanged || Stopwatch.GetElapsedTime(_lastUsageSaveAttempt, now) < TimeSpan.FromSeconds(30))
            return;

        _lastUsageSaveAttempt = now;
        try
        {
            SaveState();
        }
        catch (IOException ex)
        {
            Debug.WriteLine(ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            Debug.WriteLine(ex.Message);
        }
    }

    private static string FormatUsageDuration(TimeSpan elapsed) => elapsed.TotalHours >= 1
        ? $"{(long)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
        : $"{elapsed.Minutes:00}:{elapsed.Seconds:00}";

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton.ContextMenu.PlacementTarget = SettingsButton;
        SettingsButton.ContextMenu.IsOpen = true;
    }

    private void UsageLog_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton.ContextMenu.IsOpen = false;
        AccumulateViewedTime(Stopwatch.GetTimestamp());
        SetViewedDestination(null);

        var panel = (Brush)FindResource("PanelBrush");
        var edge = (Brush)FindResource("EdgeBrush");
        var dialog = new Window
        {
            Owner = this,
            Title = "사용 기록",
            Width = 700,
            Height = 440,
            MinWidth = 490,
            MinHeight = 250,
            Background = panel,
            Foreground = Foreground,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        if (_state.UsageLog.Count == 0)
        {
            dialog.Content = new TextBlock
            {
                Text = "아직 기록된 사용 시간이 없습니다.",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        else
        {
            var headers = new Style(typeof(DataGridColumnHeader));
            headers.Setters.Add(new Setter(BackgroundProperty, (Brush)FindResource("AccentSurfaceBrush")));
            headers.Setters.Add(new Setter(ForegroundProperty, Foreground));
            headers.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 6, 8, 6)));

            var table = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                Background = panel,
                Foreground = Foreground,
                RowBackground = panel,
                AlternatingRowBackground = (Brush)FindResource("AccentSurfaceBrush"),
                BorderBrush = edge,
                HorizontalGridLinesBrush = edge,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                ColumnHeaderStyle = headers,
                Margin = new Thickness(12),
                ItemsSource = _state.UsageLog.AsEnumerable().Reverse().Select(session => new
                {
                    session.DestinationName,
                    Started = session.StartedAt.LocalDateTime,
                    Ended = session.EndedAt.LocalDateTime,
                    Duration = FormatUsageDuration(TimeSpan.FromTicks(session.ViewedTimeTicks)),
                }).ToList(),
            };
            table.Columns.Add(new DataGridTextColumn
            {
                Header = "목적지",
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 115,
                Binding = new Binding(nameof(UsageSession.DestinationName)),
            });
            table.Columns.Add(new DataGridTextColumn
            {
                Header = "시작",
                Width = 156,
                Binding = new Binding("Started") { StringFormat = "yyyy-MM-dd HH:mm:ss" },
            });
            table.Columns.Add(new DataGridTextColumn
            {
                Header = "종료",
                Width = 156,
                Binding = new Binding("Ended") { StringFormat = "yyyy-MM-dd HH:mm:ss" },
            });
            table.Columns.Add(new DataGridTextColumn
            {
                Header = "사용 시간",
                Width = 84,
                Binding = new Binding("Duration"),
            });
            dialog.Content = table;
        }

        dialog.ShowDialog();
        RefreshRunningStates();
    }
}
