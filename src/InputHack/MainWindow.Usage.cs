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
    private Destination? _viewedContent;
    private UsageSession? _viewingSession;
    private long _usageSampleAt = Stopwatch.GetTimestamp();
    private long _lastUsageSaveAttempt = Stopwatch.GetTimestamp();
    private bool _usageChanged;

    private void SetViewedDestination(Destination? destination, Destination? content = null)
    {
        content ??= destination;
        if (_viewedDestination == destination && _viewedContent == content)
            return;
        _viewedDestination = destination;
        _viewedContent = content;
        _viewingSession = null;
    }

    private void EndDestinationUsage(Destination destination)
    {
        if (_viewedDestination != destination)
            return;
        AccumulateViewedTime(Stopwatch.GetTimestamp());
        SetViewedDestination(null);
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
                DestinationId = destination.Id,
                DestinationName = destination.DisplayName,
                ContentId = _viewedContent?.GetContentId(),
                ContentName = _viewedContent?.Name,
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
            Width = 830,
            Height = 440,
            MinWidth = 560,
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

            DataGrid CreateTable() => new()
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
            };
            UsageSession[] sessions = _state.UsageLog.AsEnumerable().Reverse().ToArray();
            var table = CreateTable();
            table.ItemsSource = sessions.Select(session => new
            {
                session.DestinationName,
                ContentName = session.ContentName ?? "—",
                Started = session.StartedAt.LocalDateTime,
                Ended = session.EndedAt.LocalDateTime,
                Duration = FormatUsageDuration(TimeSpan.FromTicks(session.ViewedTimeTicks)),
            }).ToArray();
            table.Columns.Add(new DataGridTextColumn
            {
                Header = "탭",
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 115,
                Binding = new Binding(nameof(UsageSession.DestinationName)),
            });
            table.Columns.Add(new DataGridTextColumn
            {
                Header = "내용",
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 115,
                Binding = new Binding(nameof(UsageSession.ContentName)),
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
            DataGrid CreateTotals(string heading, Func<UsageSession, string?> key, Func<UsageSession, string?> name)
            {
                var totals = CreateTable();
                totals.ItemsSource = sessions.Where(session => key(session) is not null).GroupBy(key)
                    .Select(group => new { Name = name(group.First()), Ticks = group.Sum(row => row.ViewedTimeTicks) })
                    .OrderByDescending(row => row.Ticks)
                    .Select(row => new { row.Name, Duration = FormatUsageDuration(TimeSpan.FromTicks(row.Ticks)) })
                    .ToArray();
                totals.Columns.Add(new DataGridTextColumn
                {
                    Header = heading,
                    Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                    Binding = new Binding("Name"),
                });
                totals.Columns.Add(new DataGridTextColumn
                {
                    Header = "누적 시간",
                    Width = 125,
                    Binding = new Binding("Duration"),
                });
                return totals;
            }

            var tabs = new TabControl { Background = panel, BorderBrush = edge };
            tabs.Items.Add(new TabItem { Header = "세션", Content = table });
            tabs.Items.Add(new TabItem
            {
                Header = "탭별 누적",
                Content = CreateTotals("탭", row => row.DestinationId?.ToString(), row => row.DestinationName),
            });
            tabs.Items.Add(new TabItem
            {
                Header = "내용별 누적",
                Content = CreateTotals("내용", row => row.ContentId, row => row.ContentName),
            });
            dialog.Content = tabs;
        }

        dialog.ShowDialog();
        RefreshRunningStates();
    }
}
