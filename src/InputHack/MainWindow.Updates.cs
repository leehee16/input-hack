using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Velopack;
using Velopack.Sources;

namespace InputHack;

public partial class MainWindow
{
    private readonly CancellationTokenSource _updateLifetime = new();
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(30) };
    private UpdateManager? _updateManager;
    private UpdateInfo? _availableUpdate;
    private bool _checkingForUpdates;
    private bool _applyingUpdate;

    private async Task InitializeUpdatesAsync()
    {
        try
        {
            _updateManager = new UpdateManager(new GithubSource(
                "https://github.com/leehee16/input-hack", accessToken: null, prerelease: false));
            if (!_updateManager.IsInstalled)
                return;

            _updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync(showStatus: false);
            _updateTimer.Start();
            await CheckForUpdatesAsync(showStatus: false);
        }
        catch
        {
            // Update availability must not interrupt app startup.
        }
    }

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton.ContextMenu.IsOpen = false;
        await CheckForUpdatesAsync(showStatus: true);
    }

    private async Task CheckForUpdatesAsync(bool showStatus)
    {
        if (_closed || _checkingForUpdates || _updateManager is null || !_updateManager.IsInstalled)
            return;

        _checkingForUpdates = true;
        if (showStatus)
        {
            UpdateBanner.Visibility = Visibility.Visible;
            UpdateMessage.Text = "업데이트를 확인하고 있습니다.";
            UpdateActionButton.Visibility = Visibility.Collapsed;
        }

        try
        {
            _availableUpdate = await _updateManager.CheckForUpdatesAsync();
            if (_availableUpdate is null)
            {
                if (showStatus)
                {
                    UpdateBanner.Visibility = Visibility.Visible;
                    UpdateMessage.Text = "최신 버전을 사용 중입니다.";
                    UpdateActionButton.Visibility = Visibility.Collapsed;
                }
                else
                {
                    UpdateBanner.Visibility = Visibility.Collapsed;
                }
                return;
            }

            UpdateBanner.Visibility = Visibility.Visible;
            UpdateMessage.Text = $"새 버전 {_availableUpdate.TargetFullRelease.Version}을 사용할 수 있습니다.";
            UpdateActionButton.Content = "다운로드 및 다시 시작";
            UpdateActionButton.IsEnabled = true;
            UpdateActionButton.Visibility = Visibility.Visible;
        }
        catch
        {
            if (showStatus)
            {
                UpdateBanner.Visibility = Visibility.Visible;
                UpdateMessage.Text = "업데이트를 확인하지 못했습니다. 나중에 다시 시도해 주세요.";
                UpdateActionButton.Visibility = Visibility.Collapsed;
            }
        }
        finally
        {
            _checkingForUpdates = false;
        }
    }

    private void ReleaseHistory_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton.ContextMenu.IsOpen = false;
        var dialog = new ReleaseHistoryWindow(GetCurrentVersion()) { Owner = this };
        dialog.ShowDialog();
        RefreshRunningStates();
    }

    private string GetCurrentVersion()
    {
        try
        {
            if (_updateManager is { IsInstalled: true })
            {
                string? current = _updateManager.CurrentVersion?.ToString();
                if (!string.IsNullOrWhiteSpace(current))
                    return current;
            }
        }
        catch
        {
            // Velopack 설치 버전을 읽지 못하면 어셈블리 버전으로 대체한다.
        }

        return Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? string.Empty;
    }

    private async void UpdateAction_Click(object sender, RoutedEventArgs e)
    {
        if (_applyingUpdate || _availableUpdate is null || _updateManager is null)
            return;

        _applyingUpdate = true;
        UpdateActionButton.IsEnabled = false;
        UpdateMessage.Text = "업데이트를 다운로드하고 있습니다. 0%";
        try
        {
            UpdateInfo update = _availableUpdate;
            await _updateManager.DownloadUpdatesAsync(update, percent =>
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_closed)
                        UpdateMessage.Text = $"업데이트를 다운로드하고 있습니다. {percent}%";
                }), _updateLifetime.Token);

            UpdateMessage.Text = "다운로드가 끝났습니다. 앱을 다시 시작합니다.";
            SaveState();
            Close();
            _updateManager.ApplyUpdatesAndRestart(update.TargetFullRelease);
        }
        catch (OperationCanceledException)
        {
            _applyingUpdate = false;
        }
        catch (Exception)
        {
            _applyingUpdate = false;
            if (!_closed)
            {
                UpdateMessage.Text = "다운로드하지 못했습니다. 다시 시도해 주세요.";
                UpdateActionButton.Content = "다시 시도";
                UpdateActionButton.IsEnabled = true;
            }
        }
    }
}
