using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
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
    private Destination? _requestedDestination;
    private IntPtr _activeAppHandle = IntPtr.Zero;
    private readonly Dictionary<IntPtr, ManagedApp> _managedApps = new();
    private int _activationVersion;
    private bool _closed;
    private bool _syncingApp;
    private bool _appMinimizedWithHost;

    private sealed record ManagedApp(Destination Destination, uint ProcessId,
        NativeMethods.WINDOWPLACEMENT OriginalPlacement, bool OriginalTopmost);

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
        _pollTimer.Tick += (_, _) =>
        {
            SyncActiveAppWindow();
            RefreshRunningStates();
        };
        _pollTimer.Start();
        SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(OwnHandle).AddHook(WindowMessage);
            InitializeDestinationShortcuts();
        };
        FrameGrid.SizeChanged += (_, _) => SyncActiveAppWindow();
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => { SyncActiveAppWindow(); }, DispatcherPriority.Loaded);
        StateChanged += (_, _) => SyncHostWindowState();
        Activated += (_, _) =>
        {
            if (SyncActiveAppWindow())
                WindowFinder.SetStacking(_activeAppHandle, Topmost, raise: true);
        };
        Closing += (_, _) => SaveState();
        Closed += (_, _) =>
        {
            _closed = true;
            DisposeDestinationShortcuts();
            _pollTimer.Stop();
            foreach (IntPtr handle in _managedApps.Keys.ToArray())
                RestoreApp(handle);
        };
    }

    private IntPtr OwnHandle => new WindowInteropHelper(this).Handle;

    // ---------- 아이콘 줄 ----------

    private void RebuildIcons()
    {
        IconStack.Children.Clear();
        _iconImages.Clear();
        foreach (Destination destination in _state.Destinations)
        {
            _iconImages[destination] = new Image
            {
                Source = GetDestinationIcon(destination),
            };

            var button = new Button
            {
                Tag = destination,
                ToolTip = destination.IsWeb
                    ? $"{destination.Name}\n{destination.Url}\n오른쪽 클릭: 목적지 메뉴"
                    : $"{destination.Name}\n{destination.ExePath}\n오른쪽 클릭: 목적지 메뉴",
                Cursor = Cursors.Hand,
            };
            button.Click += async (_, _) => await ActivateAsync(destination);
            button.ContextMenu = CreateDestinationMenu(destination);
            ApplyDestinationButtonAppearance(button);
            EnableDestinationReordering(button);
            IconStack.Children.Add(button);
        }
        UpdateDestinationSelection();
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
                    : FindAppWindow(destination) is not null;
                SetDestinationRunningState(button, running);
            }
        }
    }

    // ---------- 목적지 켜기 ----------

    private async Task ActivateAsync(Destination destination)
    {
        if (_requestedDestination == destination)
            return;

        int version = ++_activationVersion;
        _requestedDestination = destination;
        try
        {
            if (destination.IsWeb)
                await ActivateWebAsync(destination);
            else
                await ActivateAppAsync(destination, version);
            if (IsCurrentActivation(destination, version))
                RefreshRunningStates();
        }
        finally
        {
            if (version == _activationVersion)
                _requestedDestination = null;
        }
    }

    private bool IsCurrentActivation(Destination destination, int version) =>
        !_closed && version == _activationVersion && _state.Destinations.Contains(destination);

    private async Task ActivateWebAsync(Destination destination)
    {
        if (!TrySwitchAwayFromApp())
            return;
        _active = destination;
        UpdateDestinationSelection();
        if (!_webViews.TryGetValue(destination, out WebView2? webView))
        {
            ShowPlaceholder("웹 목적지를 여는 중…");
            webView = new WebView2 { Visibility = Visibility.Collapsed };
            _webViews[destination] = webView;
            FrameGrid.Children.Add(webView);
            try
            {
                _webEnvironment ??= await CoreWebView2Environment.CreateAsync(
                    userDataFolder: WebView2ProfileDir);
                if (_closed || !_webViews.ContainsKey(destination))
                    return;
                await webView.EnsureCoreWebView2Async(_webEnvironment);
                if (_closed || !_webViews.ContainsKey(destination))
                    return;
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
                if (_webViews.TryGetValue(destination, out var failedView) && failedView == webView)
                {
                    _webViews.Remove(destination);
                    FrameGrid.Children.Remove(webView);
                    webView.Dispose();
                }
                if (!_closed && _active == destination)
                    ShowPlaceholder($"내장 브라우저를 열지 못했습니다.\n{ex.Message}");
                return;
            }
        }
        if (_closed || _active != destination || !_state.Destinations.Contains(destination))
            return;
        foreach (WebView2 other in _webViews.Values)
            other.Visibility = other == webView ? Visibility.Visible : Visibility.Collapsed;
        FramePlaceholder.Visibility = Visibility.Collapsed;
        Activate();
        webView.Focus();
    }

    private void UpdateFavicon(Destination destination, WebView2 webView)
    {
        if (destination.CustomIconPng is null && _iconImages.TryGetValue(destination, out Image? image))
            image.Source = GetFavicon(webView.CoreWebView2.FaviconUri);
    }

    private static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : url;

    private OpenWindow? FindAppWindow(Destination destination)
    {
        foreach ((IntPtr handle, ManagedApp app) in _managedApps)
        {
            if (app.Destination == destination && IsSameWindow(handle, app))
                return new OpenWindow(handle, destination.WindowTitle, destination.ExePath, app.ProcessId);
        }
        return WindowFinder.FindDestination(destination, OwnHandle);
    }

    private async Task ActivateAppAsync(Destination destination, int version)
    {
        OpenWindow? window = FindAppWindow(destination);
        if (window is null)
        {
            if (!File.Exists(destination.ExePath))
            {
                MessageBox.Show(this, $"실행 파일을 찾을 수 없습니다.\n{destination.ExePath}",
                    "입력창 해킹", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                using Process? process = Process.Start(
                    new ProcessStartInfo(destination.ExePath, destination.Arguments) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                MessageBox.Show(this, $"앱을 실행하지 못했습니다.\n{ex.Message}",
                    "입력창 해킹", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            // 창이 뜰 때까지 최대 10초 기다린다.
            for (int i = 0; i < 50 && window is null; i++)
            {
                await Task.Delay(200);
                if (!IsCurrentActivation(destination, version))
                    return;
                window = FindAppWindow(destination);
            }
        }
        if (window is null)
        {
            MessageBox.Show(this, "창이 뜨는 것을 확인하지 못했습니다. 다시 눌러 보세요.",
                "입력창 해킹", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        IntPtr handle = window.Handle;
        if (!_managedApps.TryGetValue(handle, out ManagedApp? app) || !IsSameWindow(handle, app))
        {
            var placement = new NativeMethods.WINDOWPLACEMENT { Length = Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>() };
            if (!NativeMethods.GetWindowPlacement(handle, ref placement))
                return;
            app = new ManagedApp(destination, window.ProcessId, placement, WindowFinder.IsTopmost(handle));
        }

        bool switchingWindow = _activeAppHandle != handle;
        if (switchingWindow && !TrySwitchAwayFromApp())
            return;
        _managedApps[handle] = app with { Destination = destination };
        _active = destination;
        UpdateDestinationSelection();
        ShowPlaceholder(destination.Name);

        bool transitionsDisabled = switchingWindow && WindowFinder.SetTransitionsDisabled(handle, true);
        bool cloaked = false;
        _syncingApp = true;
        try
        {
            _activeAppHandle = handle;
            if (switchingWindow)
            {
                if (NativeMethods.IsIconic(handle) || NativeMethods.IsZoomed(handle))
                    cloaked = WindowFinder.SetCloaked(handle, true);
                else if (NativeMethods.IsWindowVisible(handle))
                    NativeMethods.ShowWindow(handle, NativeMethods.SW_HIDE);
            }

            // Fit the incoming window before revealing it at its final position.
            if (!WindowFinder.MoveIntoFrame(handle, FrameRectPhysical(), restore: true))
            {
                HandleFitFailure();
                return;
            }
            WindowFinder.SetStacking(handle, Topmost, raise: true);
            if (!RevealApp(handle))
            {
                HandleFitFailure();
                return;
            }
        }
        finally
        {
            if (cloaked)
                WindowFinder.SetCloaked(handle, false);
            if (transitionsDisabled)
                WindowFinder.SetTransitionsDisabled(handle, false);
            _syncingApp = false;
        }
        if (!NativeMethods.SetForegroundWindow(handle) && Activate())
            NativeMethods.SetForegroundWindow(handle);
    }

    private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey)
            handled = HandleDestinationHotkey(wParam);
        else if (message == NativeMethods.WM_WINDOWPOSCHANGED)
            SyncActiveAppWindow();
        return IntPtr.Zero;
    }

    private bool SyncActiveAppWindow()
    {
        IntPtr handle = _activeAppHandle;
        if (_syncingApp || _closed || handle == IntPtr.Zero || NativeMethods.IsIconic(OwnHandle) ||
            PresentationSource.FromVisual(FrameGrid) is null)
            return false;
        if (!IsSameWindow(handle, _managedApps[handle]))
        {
            _managedApps.Remove(handle);
            _activeAppHandle = IntPtr.Zero;
            _active = null;
            UpdateDestinationSelection();
            ShowPlaceholder("앱 창이 닫혔습니다. 아이콘을 누르면 다시 열립니다.");
            return false;
        }
        if (NativeMethods.IsIconic(handle) || !NativeMethods.IsWindowVisible(handle))
            return false;

        _syncingApp = true;
        try
        {
            if (WindowFinder.MoveIntoFrame(handle, FrameRectPhysical(), restore: NativeMethods.IsZoomed(handle)))
                return true;
            HandleFitFailure();
            return false;
        }
        finally
        {
            _syncingApp = false;
        }
    }

    private void SyncHostWindowState()
    {
        IntPtr handle = _activeAppHandle;
        if (!_managedApps.TryGetValue(handle, out ManagedApp? app) || !IsSameWindow(handle, app))
            return;
        if (WindowState == WindowState.Minimized)
        {
            if (!NativeMethods.IsIconic(handle))
            {
                NativeMethods.ShowWindow(handle, NativeMethods.SW_SHOWMINNOACTIVE);
                _appMinimizedWithHost = NativeMethods.IsIconic(handle);
            }
            return;
        }
        if (_appMinimizedWithHost)
        {
            _appMinimizedWithHost = false;
            NativeMethods.ShowWindow(handle, NativeMethods.SW_SHOWNOACTIVATE);
        }
        if (SyncActiveAppWindow())
            WindowFinder.SetStacking(handle, Topmost, raise: true);
    }

    private void HandleFitFailure()
    {
        string? name = _active?.Name;
        IntPtr handle = _activeAppHandle;
        if (!ParkActiveApp())
        {
            _activeAppHandle = IntPtr.Zero;
            RestoreApp(handle);
        }
        _active = null;
        UpdateDestinationSelection();
        ShowPlaceholder($"'{name}' 창이 액자 크기에 맞지 않습니다.\n액자를 넓힌 뒤 아이콘을 다시 눌러 주세요.");
    }

    private static bool RevealApp(IntPtr handle)
    {
        if (NativeMethods.IsWindowVisible(handle))
            return true;

        return NativeMethods.SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER |
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private void ShowPlaceholder(string text)
    {
        foreach (WebView2 webView in _webViews.Values)
            webView.Visibility = Visibility.Collapsed;
        FramePlaceholder.Text = text;
        FramePlaceholder.Visibility = Visibility.Visible;
    }

    private static bool IsSameWindow(IntPtr handle, ManagedApp app) =>
        NativeMethods.GetWindowThreadProcessId(handle, out uint processId) != 0 && processId == app.ProcessId;

    private bool TrySwitchAwayFromApp()
    {
        if (ParkActiveApp())
            return true;
        MessageBox.Show(this, "현재 앱 창을 숨길 수 없습니다. 앱을 닫거나 창을 최소화한 뒤 다시 전환해 주세요.",
            "입력창 해킹", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private bool ParkActiveApp()
    {
        IntPtr handle = _activeAppHandle;
        _activeAppHandle = IntPtr.Zero;
        if (!_managedApps.TryGetValue(handle, out ManagedApp? app) || !IsSameWindow(handle, app))
        {
            _appMinimizedWithHost = false;
            return true;
        }
        bool transitionsDisabled = WindowFinder.SetTransitionsDisabled(handle, true);
        NativeMethods.ShowWindow(handle, NativeMethods.SW_HIDE);
        if (transitionsDisabled)
            WindowFinder.SetTransitionsDisabled(handle, false);
        if (NativeMethods.IsWindowVisible(handle))
        {
            _activeAppHandle = handle;
            return false;
        }
        _appMinimizedWithHost = false;
        WindowFinder.SetStacking(handle, app.OriginalTopmost, raise: false);
        return true;
    }

    private void RestoreApp(IntPtr handle)
    {
        if (!_managedApps.Remove(handle, out ManagedApp? app) || !IsSameWindow(handle, app))
            return;
        WindowFinder.SetStacking(handle, app.OriginalTopmost, raise: false);
        NativeMethods.SetWindowPlacement(handle, app.OriginalPlacement);
    }

    private Rect FrameRectPhysical()
    {
        return new Rect(FrameGrid.PointToScreen(new Point()),
            FrameGrid.PointToScreen(new Point(FrameGrid.ActualWidth, FrameGrid.ActualHeight)));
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
            UpdateDestinationSelection();
            ShowPlaceholder("왼쪽 아이콘을 눌러 목적지를 여세요");
        }
        foreach (IntPtr handle in _managedApps.Where(pair => pair.Value.Destination == destination)
                     .Select(pair => pair.Key).ToArray())
            RestoreApp(handle);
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
        SyncActiveAppWindow();
    }

    private void Topmost_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        if (SyncActiveAppWindow())
            WindowFinder.SetStacking(_activeAppHandle, Topmost, raise: true);
        _state.Topmost = Topmost;
        UpdateTopmostButton();
        SaveState();
    }

    private void UpdateTopmostButton() => ApplyTopmostButtonAppearance();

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
