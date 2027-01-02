using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using Velopack;
using Velopack.Sources;

namespace InputHack;

public partial class MainWindow
{
    private readonly CancellationTokenSource _updateLifetime = new();
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(30) };
    private DispatcherTimer? _updateNoticeTimer;
    private UpdateManager? _updateManager;
    private UpdateInfo? _availableUpdate;
    private bool _checkingForUpdates;
    private bool _showUpdateCheckStatus;
    private bool _updateCheckSuperseded;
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
        if (_closed || _applyingUpdate || _updateManager is null || !_updateManager.IsInstalled)
            return;

        if (_checkingForUpdates)
        {
            if (showStatus && !_updateCheckSuperseded)
            {
                _showUpdateCheckStatus = true;
                if (_availableUpdate is null)
                    ShowUpdateNotice(UpdateIndicator.CheckingText, "업데이트를 확인하고 있습니다.");
            }
            return;
        }

        _checkingForUpdates = true;
        _showUpdateCheckStatus = showStatus;
        _updateCheckSuperseded = false;
        if (showStatus && _availableUpdate is null)
            ShowUpdateNotice(UpdateIndicator.CheckingText, "업데이트를 확인하고 있습니다.");

        try
        {
            UpdateInfo? update = await _updateManager.CheckForUpdatesAsync();
            if (_closed || _updateCheckSuperseded)
                return;
            // 방어: 설치된 버전보다 새롭지 않으면 업데이트가 아니다(이미 받은 버전을 다시 권하지 않는다).
            if (update is not null && _updateManager.CurrentVersion is { } current &&
                update.TargetFullRelease.Version <= current)
                update = null;

            if (update is null)
            {
                _availableUpdate = null;
                if (_showUpdateCheckStatus)
                    ShowUpdateNotice(UpdateIndicator.UpToDate(CurrentVersionText),
                        "최신 버전을 사용 중입니다. 클릭하면 버전 기록을 엽니다.", transient: true);
                else
                    HideUpdateIndicator();
                return;
            }

            _availableUpdate = update;
            ShowUpdateNotice(
                UpdateIndicator.Available(CurrentVersionText, update.TargetFullRelease.Version.ToString()),
                "클릭하면 새 버전을 다운로드하고 다시 시작합니다.");
        }
        catch
        {
            if (!_closed && !_updateCheckSuperseded && _showUpdateCheckStatus)
                ShowUpdateNotice(UpdateIndicator.FailedText,
                    "업데이트를 확인하지 못했습니다. 나중에 다시 시도해 주세요.", transient: true);
        }
        finally
        {
            _checkingForUpdates = false;
        }
    }

    private void UpdateIndicator_Click(object sender, RoutedEventArgs e)
    {
        if (_applyingUpdate)
            return;
        if (_availableUpdate is not null)
            _ = ApplyUpdateAsync(_availableUpdate);
        else
            OpenReleaseHistory();
    }

    private void ReleaseHistory_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton.ContextMenu.IsOpen = false;
        OpenReleaseHistory();
    }

    private void OpenReleaseHistory()
    {
        var dialog = new ReleaseHistoryWindow(GetCurrentVersion()) { Owner = this };
        dialog.ShowDialog();
        RefreshRunningStates();
    }

    private string CurrentVersionText => UpdateIndicator.FormatVersion(GetCurrentVersion());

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

    private void ShowUpdateNotice(string text, string tooltip, bool transient = false)
    {
        _updateNoticeTimer?.Stop();
        UpdateButton.Content = text;
        UpdateButton.ToolTip = tooltip;
        UpdateButton.Visibility = Visibility.Visible;
        if (!transient)
            return;
        _updateNoticeTimer ??= CreateUpdateNoticeTimer();
        _updateNoticeTimer.Start();
    }

    private void HideUpdateIndicator()
    {
        _updateNoticeTimer?.Stop();
        UpdateButton.Visibility = Visibility.Collapsed;
    }

    private DispatcherTimer CreateUpdateNoticeTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_availableUpdate is null && !_applyingUpdate)
                UpdateButton.Visibility = Visibility.Collapsed;
        };
        return timer;
    }

    private async Task ApplyUpdateAsync(UpdateInfo update)
    {
        if (_applyingUpdate || _updateManager is null)
            return;

        _applyingUpdate = true;
        _updateCheckSuperseded = true;
        UpdateButton.IsEnabled = false;
        string current = CurrentVersionText;
        string target = UpdateIndicator.FormatVersion(update.TargetFullRelease.Version.ToString());
        bool downloading = true;
        bool preparingRestart = false;
        _updateNoticeTimer?.Stop();
        ShowUpdateNotice(UpdateIndicator.Progress(current, target, 0), "업데이트를 다운로드하고 있습니다.");
        try
        {
            await _updateManager.DownloadUpdatesAsync(update, percent =>
                Dispatcher.BeginInvoke(() =>
                {
                    if (downloading && !_closed)
                        UpdateButton.Content = UpdateIndicator.Progress(current, target, percent);
                }), _updateLifetime.Token);

            downloading = false;
            if (_closed)
                return;
            UpdateButton.Content = UpdateIndicator.Progress(current, target, 100);
            preparingRestart = true;
            await PrepareForUpdateRestartAsync();
            _availableUpdate = null;
            // Update.exe 가 지금 앱이 끝나기를 기다렸다가 새 버전을 설치하고 다시 실행한다(이 호출이 프로세스를 끝낸다).
            _updateManager.ApplyUpdatesAndRestart(update.TargetFullRelease);
        }
        catch (Exception)
        {
            _availableUpdate = update;
            if (_closed)
                return;
            ShowUpdateNotice(UpdateIndicator.ApplyFailedText, "업데이트를 적용하지 못했습니다. 눌러서 다시 시도해 주세요.");
            if (preparingRestart)
            {
                RestoreShortcutRegistrations(_state.NextShortcut, _state.PreviousShortcut);
                _pollTimer.Start();
                _updateTimer.Start();
                if (_active is not null)
                    _ = ActivateAsync(_active);
            }
        }
        finally
        {
            downloading = false;
            _applyingUpdate = false;
            if (!_closed)
                UpdateButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// 새 버전을 적용하기 전에 앱이 붙잡고 있는 것을 먼저 정리한다.
    /// 설치 폴더(current)를 통째로 바꿔야 하므로 WebView2 자식 프로세스·관리 중인 앱 창·단축키 등록을 먼저 풀고
    /// 잠시 기다려 파일 잠금이 풀리게 한다.
    /// </summary>
    private async Task PrepareForUpdateRestartAsync()
    {
        SaveState();
        _pollTimer.Stop();
        _updateTimer.Stop();
        RefreshSidebarWindowPreviews();
        // Update.exe와 그 자식 프로세스가 설치 폴더를 작업 디렉터리로 물려받지 않게 먼저 옮긴다.
        try
        {
            string safe = ProcessStartDirectory.FallbackWorkingDirectory();
            if (safe.Length > 0 &&
                !string.Equals(safe, Environment.CurrentDirectory, StringComparison.OrdinalIgnoreCase))
                Environment.CurrentDirectory = safe;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 정리를 계속한다.
        }
        foreach (IntPtr handle in _managedApps.Keys.ToArray())
            RestoreApp(handle);
        foreach ((Destination destination, WebView2 view) in _webViews.ToArray())
            DisposeWebView(destination, view);
        DisposeDestinationShortcuts();
        DisposeExternalWindowEvents();
        // WebView2 자식 프로세스와 열린 파일 핸들이 빠지기를 잠시 기다린다.
        await Task.Delay(500);
    }
}
