using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace InputHack;

public partial class MainWindow : Window
{
    private static readonly string StateDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "InputHack");
    private static readonly string StatePath = Path.Combine(StateDir, "destinations.json");
    /// <summary>내장 브라우저 로그인 프로필. 프로그램 전용 폴더를 쓴다.</summary>
    private static readonly string WebView2ProfileDir = Path.Combine(StateDir, "WebView2Profile");

    private SavedState _state = new();
    private readonly DispatcherTimer _pollTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>웹 목적지마다 유지하는 WebView2. 초안이 탭 안에 남는다.</summary>
    private readonly Dictionary<Destination, WebView2> _webViews = new();
    private readonly Dictionary<Destination, Image> _iconImages = new();
    private CoreWebView2Environment? _webEnvironment;
    private Destination? _active;
    private IntPtr _activeAppHandle = IntPtr.Zero;

    public MainWindow()
    {
        InitializeComponent();
        LoadState();
        Left = _state.Left;
        Top = _state.Top;
        Width = _state.Width;
        Height = _state.Height;
        Topmost = _state.Topmost;
        UpdateTopmostButton();
        RebuildIcons();
        _pollTimer.Tick += (_, _) => RefreshRunningStates();
        _pollTimer.Start();
        // 액자를 움직이거나 크기를 바꾸면 앱 창도 따라온다.
        LocationChanged += (_, _) => SyncActiveAppWindow();
        SizeChanged += (_, _) => SyncActiveAppWindow();
        Closing += (_, _) => SaveState();
    }

    private IntPtr OwnHandle => new WindowInteropHelper(this).Handle;

    // ---------- 아이콘 줄 ----------

    private void RebuildIcons()
    {
        IconStack.Children.Clear();
        _iconImages.Clear();
        foreach (Destination destination in _state.Destinations)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var image = new Image
            {
                Width = 36,
                Height = 36,
                Source = destination.IsWeb
                    ? null
                    : WindowFinder.GetExeIcon(destination.ExePath),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            _iconImages[destination] = image;
            panel.Children.Add(image);
            if (destination.IsWeb && image.Source is null)
            {
                // 파비콘이 오기 전에는 이름 첫 글자를 보여준다.
                panel.Children.Insert(0, new TextBlock
                {
                    Text = destination.Name.Length > 0 ? destination.Name[..1] : "웹",
                    Foreground = Brushes.White,
                    FontSize = 20,
                    FontWeight = FontWeights.Bold,
                    TextAlignment = TextAlignment.Center,
                });
            }
            panel.Children.Add(new TextBlock
            {
                Text = destination.Name,
                Foreground = Brushes.White,
                FontSize = 11,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

            var button = new Button
            {
                Content = panel,
                Tag = destination,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ToolTip = destination.IsWeb
                    ? $"{destination.Name}\n{destination.Url}\n오른쪽 클릭: 등록 해제"
                    : $"{destination.Name}\n{destination.ExePath}\n오른쪽 클릭: 등록 해제",
                Cursor = Cursors.Hand,
            };
            button.Click += async (_, _) => await ActivateAsync(destination);
            button.MouseRightButtonUp += (_, _) => RemoveDestination(destination);
            IconStack.Children.Add(button);
        }
        RefreshRunningStates();
    }

    /// <summary>켜져 있지 않은 목적지 아이콘을 흐리게 표시한다.</summary>
    private void RefreshRunningStates()
    {
        foreach (object child in IconStack.Children)
        {
            if (child is Button button && button.Tag is Destination destination)
            {
                bool running = destination.IsWeb
                    ? _webViews.ContainsKey(destination)
                    : WindowFinder.IsRunning(destination, OwnHandle);
                button.Opacity = running ? 1.0 : 0.35;
            }
        }
    }

    // ---------- 목적지 켜기 ----------

    private async Task ActivateAsync(Destination destination)
    {
        if (destination.IsWeb)
            await ActivateWebAsync(destination);
        else
            await ActivateAppAsync(destination);
        RefreshRunningStates();
    }

    private async Task ActivateWebAsync(Destination destination)
    {
        _active = destination;
        _activeAppHandle = IntPtr.Zero;
        if (!_webViews.TryGetValue(destination, out WebView2? webView))
        {
            webView = new WebView2 { Visibility = Visibility.Collapsed };
            _webViews[destination] = webView;
            FrameGrid.Children.Add(webView);
            try
            {
                _webEnvironment ??= await CoreWebView2Environment.CreateAsync(
                    userDataFolder: WebView2ProfileDir);
                await webView.EnsureCoreWebView2Async(_webEnvironment);
                webView.CoreWebView2.DocumentTitleChanged += (_, _) =>
                {
                    string title = webView.CoreWebView2.DocumentTitle;
                    if (title.Length > 0 && destination.Name == HostOf(destination.Url))
                    {
                        destination.Name = title;
                        SaveState();
                        RebuildIcons();
                    }
                };
                webView.CoreWebView2.FaviconChanged += (_, _) => UpdateFavicon(destination, webView);
                webView.Source = new Uri(destination.Url);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    $"내장 브라우저를 열지 못했습니다.\n{ex.Message}\n\nWebView2 런타임이 설치돼 있는지 확인해 주세요.",
                    "입력창 해킹", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        foreach (WebView2 other in _webViews.Values)
            other.Visibility = other == webView ? Visibility.Visible : Visibility.Collapsed;
        FramePlaceholder.Visibility = Visibility.Collapsed;
        Activate();
        webView.Focus();
    }

    private void UpdateFavicon(Destination destination, WebView2 webView)
    {
        string faviconUri = webView.CoreWebView2.FaviconUri;
        if (faviconUri.Length == 0 || !_iconImages.TryGetValue(destination, out Image? image))
            return;
        try
        {
            image.Source = new BitmapImage(new Uri(faviconUri));
        }
        catch
        {
            // 파비콘을 못 받아도 이름 첫 글자로 충분하다.
        }
    }

    private static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : url;

    private async Task ActivateAppAsync(Destination destination)
    {
        OpenWindow? window = WindowFinder.FindDestination(destination, OwnHandle);
        if (window is null)
        {
            if (!File.Exists(destination.ExePath))
            {
                MessageBox.Show(this, $"실행 파일을 찾을 수 없습니다.\n{destination.ExePath}",
                    "입력창 해킹", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Process.Start(new ProcessStartInfo(destination.ExePath, destination.Arguments)
            {
                UseShellExecute = true,
            });
            // 창이 뜰 때까지 최대 10초 기다린다.
            for (int i = 0; i < 50 && window is null; i++)
            {
                await Task.Delay(200);
                window = WindowFinder.FindDestination(destination, OwnHandle);
            }
        }
        if (window is null)
        {
            MessageBox.Show(this, "창이 뜨는 것을 확인하지 못했습니다. 다시 눌러 보세요.",
                "입력창 해킹", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _active = destination;
        _activeAppHandle = window.Handle;
        foreach (WebView2 webView in _webViews.Values)
            webView.Visibility = Visibility.Collapsed;
        FramePlaceholder.Visibility = Visibility.Visible;
        FramePlaceholder.Text = destination.Name;

        bool fitted = WindowFinder.MoveIntoFrame(window.Handle, FrameRectPhysical());
        if (!fitted)
        {
            MessageBox.Show(this,
                $"'{destination.Name}' 창이 액자 크기를 받아들이지 않았습니다.\n" +
                "최대화를 풀고 크기를 강제해 봤지만 창 크기가 액자와 다릅니다.\n" +
                "앱의 최소 크기가 액자보다 크거나, 관리자 권한으로 뜬 앱일 수 있습니다.\n" +
                "웹 화면이면 주소로 등록하면 내장 브라우저로 열립니다.",
                "입력창 해킹", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    /// <summary>액자가 움직이면 지금 보고 있는 앱 창을 액자 자리로 다시 맞춘다.</summary>
    private void SyncActiveAppWindow()
    {
        if (_active is { IsWeb: false } && _activeAppHandle != IntPtr.Zero &&
            NativeMethods.IsWindow(_activeAppHandle))
        {
            WindowFinder.MoveIntoFrame(_activeAppHandle, FrameRectPhysical(), foreground: false);
        }
    }

    /// <summary>액자 영역의 화면 좌표(물리 픽셀).</summary>
    private Rect FrameRectPhysical()
    {
        Point topLeftDip = FrameBorder.TranslatePoint(new Point(0, 0), this);
        var dpi = VisualTreeHelper.GetDpi(this);
        double x = (Left + topLeftDip.X) * dpi.DpiScaleX;
        double y = (Top + topLeftDip.Y) * dpi.DpiScaleY;
        double width = FrameBorder.ActualWidth * dpi.DpiScaleX;
        double height = FrameBorder.ActualHeight * dpi.DpiScaleY;
        return new Rect(x, y, width, height);
    }

    // ---------- 등록 / 해제 ----------

    private void Register_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new RegisterWindow(OwnHandle) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is not null)
        {
            _state.Destinations.Add(dialog.Result);
            SaveState();
            RebuildIcons();
        }
    }

    private void RemoveDestination(Destination destination)
    {
        MessageBoxResult answer = MessageBox.Show(this,
            $"'{destination.Name}' 등록을 해제할까요?",
            "입력창 해킹", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK)
            return;
        if (_webViews.Remove(destination, out WebView2? webView))
        {
            FrameGrid.Children.Remove(webView);
            webView.Dispose();
        }
        if (_active == destination)
        {
            _active = null;
            _activeAppHandle = IntPtr.Zero;
            FramePlaceholder.Visibility = Visibility.Visible;
            FramePlaceholder.Text = "왼쪽 아이콘을 눌러 목적지를 여세요";
        }
        _state.Destinations.Remove(destination);
        SaveState();
        RebuildIcons();
    }

    // ---------- 창 조작 / 저장 ----------

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
            return;
        DragMove();
        // 끌기가 끝나면 앱 창을 액자 자리로 다시 맞추고 앞으로 가져온다.
        if (_active is { IsWeb: false } && _activeAppHandle != IntPtr.Zero &&
            NativeMethods.IsWindow(_activeAppHandle))
        {
            WindowFinder.MoveIntoFrame(_activeAppHandle, FrameRectPhysical());
        }
    }

    private void Topmost_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        _state.Topmost = Topmost;
        UpdateTopmostButton();
        SaveState();
    }

    /// <summary>고정 켜짐/꺼짐을 글자·색·투명도로 구분해 보여준다.</summary>
    private void UpdateTopmostButton()
    {
        if (Topmost)
        {
            TopmostButton.Content = "📌 고정 켜짐";
            TopmostButton.Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x5A, 0x8C));
            TopmostButton.Foreground = Brushes.White;
            TopmostButton.Opacity = 1.0;
            TopmostButton.ToolTip = "맨 위에 고정 중. 누르면 끔";
        }
        else
        {
            TopmostButton.Content = "📌 고정 꺼짐";
            TopmostButton.Background = Brushes.Transparent;
            TopmostButton.Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x99));
            TopmostButton.Opacity = 0.6;
            TopmostButton.ToolTip = "맨 위에 고정 꺼짐. 누르면 켬";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void LoadState()
    {
        try
        {
            if (File.Exists(StatePath))
            {
                string json = File.ReadAllText(StatePath);
                _state = JsonSerializer.Deserialize<SavedState>(json) ?? new SavedState();
                foreach (Destination d in _state.Destinations)
                {
                    // 옛 저장 파일에는 Kind가 없다. 주소가 없으면 앱 목적지로 본다.
                    if (d.Kind.Length == 0)
                        d.Kind = d.Url.Length > 0 ? "web" : "app";
                    if (d.TitleKey.Length == 0)
                        d.TitleKey = WindowFinder.ExtractTitleKey(d.WindowTitle);
                    if (d.WindowTitle.Length > 0 &&
                        string.Equals(d.Name, Path.GetFileNameWithoutExtension(d.ExePath),
                            StringComparison.OrdinalIgnoreCase))
                        d.Name = d.WindowTitle;
                }
            }
        }
        catch
        {
            _state = new SavedState();
        }
    }

    private void SaveState()
    {
        _state.Left = Left;
        _state.Top = Top;
        _state.Width = Width;
        _state.Height = Height;
        _state.Topmost = Topmost;
        Directory.CreateDirectory(StateDir);
        string json = JsonSerializer.Serialize(_state,
            new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(StatePath, json);
    }
}
