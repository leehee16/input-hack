using System.Diagnostics;
using System.Windows;

namespace InputHack;

/// <summary>
/// GitHub Releases에서 받은 버전별 변경 내용을 보여 주는 모달 창.
/// 불러오기 실패·오프라인·요청 한도 초과는 창 안의 안내와 릴리스 페이지 열기 버튼으로 처리한다.
/// </summary>
public partial class ReleaseHistoryWindow : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly string _currentVersion;
    private bool _loading;

    public ReleaseHistoryWindow(string? currentVersion)
    {
        InitializeComponent();
        _currentVersion = ReleaseHistoryParser.NormalizeVersion(currentVersion);
        CurrentVersionText.Text = _currentVersion.Length > 0
            ? $"현재 버전 {_currentVersion}"
            : "현재 버전 정보 없음";
        Loaded += async (_, _) => await LoadReleasesAsync();
        Closed += (_, _) => _lifetime.Cancel();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await LoadReleasesAsync();
    }

    private async Task LoadReleasesAsync()
    {
        if (_loading)
            return;

        _loading = true;
        RefreshButton.IsEnabled = false;
        StatusText.Visibility = Visibility.Visible;
        StatusText.Text = "릴리스 정보를 불러오는 중…";
        ErrorPanel.Visibility = Visibility.Collapsed;
        ReleaseList.ItemsSource = null;

        try
        {
            string json = await ReleaseHistoryClient.FetchReleasesJsonAsync(_lifetime.Token);
            if (_lifetime.IsCancellationRequested)
                return;

            IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(json, _currentVersion);
            ReleaseList.ItemsSource = entries;
            if (entries.Count == 0)
            {
                StatusText.Text = "표시할 릴리스가 없습니다.";
                StatusText.Visibility = Visibility.Visible;
            }
            else
            {
                StatusText.Visibility = Visibility.Collapsed;
            }
        }
        catch (OperationCanceledException)
        {
            // 창이 닫히는 중이면 아무것도 하지 않는다.
        }
        catch (ReleaseHistoryFetchException ex)
        {
            ShowError(ex.Message);
        }
        catch (FormatException)
        {
            ShowError("릴리스 정보를 해석하지 못했습니다. 잠시 후 다시 시도하거나 GitHub 릴리스 페이지에서 확인해 주세요.");
        }
        catch (Exception)
        {
            ShowError("릴리스 정보를 불러오지 못했습니다. 잠시 후 다시 시도하거나 GitHub 릴리스 페이지에서 확인해 주세요.");
        }
        finally
        {
            _loading = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        if (_lifetime.IsCancellationRequested)
            return;
        StatusText.Visibility = Visibility.Collapsed;
        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
        ReleaseList.ItemsSource = null;
    }

    private void OpenRelease_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url })
            OpenUrl(url);
    }

    private void OpenReleasesPage_Click(object sender, RoutedEventArgs e)
    {
        OpenUrl(ReleaseHistoryClient.ReleasesPageUrl);
    }

    private static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true,
                WorkingDirectory = ProcessStartDirectory.FallbackWorkingDirectory(),
            });
        }
        catch
        {
            // 기본 브라우저를 열지 못해도 창은 그대로 둔다.
        }
    }
}
