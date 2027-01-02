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
    private const string NoDestinationMessage = "왼쪽에서 탭을 선택하거나 앱의 제목 표시줄을 사이드바에 놓으세요";
    private static readonly string StateDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "InputHack");
    private static readonly string StatePath = Path.Combine(StateDir, "destinations.json");
    /// <summary>내장 브라우저 로그인 프로필. 프로그램 전용 폴더를 쓴다.</summary>
    private static readonly string WebView2ProfileDir = Path.Combine(StateDir, "WebView2Profile");

    private SavedState _state = new();
    private bool _stateLoadFailed;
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
    /// <summary>액자와 함께 최소화한 앱 창들. 액자를 복원하면 다시 액자 뒤에 둔다.</summary>
    private readonly HashSet<IntPtr> _parkedMinimizedWithHost = new();
    /// <summary>액자가 비활성화(WM_ENABLE FALSE)되어 같은 스레드의 모달 대화상자가 열려 있는 동안.</summary>
    private bool _modalDialogOpen;
    /// <summary>모달 대화상자 때문에 액자에 표시 중인 앱 창을 액자 바로 뒤로 잠시 내려 두었는지.</summary>
    private bool _appParkedForModal;

    /// <summary>
    /// 관리 중인 앱 창 하나의 원래 상태. 액자 뒤로 내려 가리는 z-order 방식이라
    /// 원래 위치·크기·topmost·앞뒤 순서(OriginalPrevHandle)를 함께 기억했다가 복원한다.
    /// </summary>
    private sealed record ManagedApp(Destination Destination, uint ProcessId,
        NativeMethods.WINDOWPLACEMENT OriginalPlacement, bool OriginalTopmost, IntPtr OriginalPrevHandle);

    public MainWindow()
    {
        InitializeComponent();
        LoadState();
        Left = _state.Left;
        Top = _state.Top;
        Width = _state.Width;
        Height = _state.Height;
        double sidebarFraction = _state.SidebarFraction is > 0 and < 1
            ? _state.SidebarFraction : new SavedState().SidebarFraction;
        SidebarColumn.Width = new GridLength(sidebarFraction, GridUnitType.Star);
        ContentColumn.Width = new GridLength(1 - sidebarFraction, GridUnitType.Star);
        Topmost = _state.Topmost;
        UpdateTopmostButton();
        RebuildIcons();
        _pollTimer.Tick += (_, _) =>
        {
            SyncActiveAppWindow();
            PruneClosedManagedApps();
            RefreshRunningStates();
            EnforceParkedApps();
        };
        _pollTimer.Start();
        SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(OwnHandle).AddHook(WindowMessage);
            InitializeDestinationShortcuts();
            InitializeExternalWindowEvents();
        };
        FrameGrid.SizeChanged += (_, _) => SyncFrameWindowPositions();
        DpiChanged += (_, _) =>
        {
            _appFits.Clear();
            Dispatcher.InvokeAsync(SyncFrameWindowPositions, DispatcherPriority.Loaded);
            QueueSidebarWindowPreviewRefresh();
        };
        StateChanged += (_, _) => SyncHostWindowState();
        StateChanged += (_, _) => QueueSidebarWindowPreviewRefresh();
        SidebarScrollViewer.SizeChanged += (_, _) => QueueSidebarWindowPreviewRefresh();
        SidebarScrollViewer.ScrollChanged += (_, _) => QueueSidebarWindowPreviewRefresh();
        Activated += (_, _) =>
        {
            // 우클릭 등으로 액자가 활성화될 때 활성 앱 창을 위로 올리는 대신 액자를 앱 창 바로 뒤로 내린다.
            // 앱 창을 HWND_TOPMOST로 올리면 열린 우클릭 메뉴 팝업을 덮을 수 있고,
            // 액자가 위로 올라온 순간 액자 영역의 빈 판이 드러나 보인다.
            // 모달 대화상자가 떠 있는 동안에는 앱 창을 액자 뒤로 내려 둔 상태를 유지한다(대화상자를 덮지 않게).
            if (!IsModalOpen)
            {
                SyncActiveAppWindow();
                KeepDisplayedAppsInFront();
            }
            SyncFrameContent();
            if (IsModalOpen)
                return;
            // Windows가 활성화 처리 뒤에 액자를 밴드 맨 위로 올리는 경우까지 한 박자 뒤에 다시 맞춘다.
            Dispatcher.InvokeAsync(() =>
            {
                if (!_closed && !IsModalOpen)
                    KeepDisplayedAppsInFront();
            }, DispatcherPriority.Loaded);
        };
        Closing += (_, _) => SaveState();
        Loaded += (_, _) => ShowStateLoadError();
        Loaded += async (_, _) => await InitializeUpdatesAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            _updateLifetime.Cancel();
            _updateTimer.Stop();
            DisposeDestinationShortcuts();
            DisposeExternalWindowEvents();
            _pollTimer.Stop();
            ClearSidebarWindowPreviews();
            foreach (IntPtr handle in _managedApps.Keys.ToArray())
                RestoreApp(handle);
        };
    }

    private IntPtr OwnHandle => new WindowInteropHelper(this).Handle;

    // ---------- 아이콘 줄 ----------

    private void RebuildIcons()
    {
        ClearSidebarWindowPreviews();
        IncludedDestinationsGrid.Children.Clear();
        ExcludedDestinationsGrid.Children.Clear();
        BottomDestinationsGrid.Children.Clear();
        _sidebarRows.Clear();
        _iconImages.Clear();
        _activityLabels.Clear();
        foreach (Destination destination in _state.Destinations)
        {
            _iconImages[destination] = new Image
            {
                Source = GetDestinationIcon(destination),
            };

            var button = new Button
            {
                Tag = destination,
                Cursor = Cursors.Hand,
            };
            button.Click += async (_, e) =>
            {
                if (ReferenceEquals(e.Source, button))
                    await ActivateAsync(destination);
            };
            button.ContextMenu = CreateDestinationMenu(destination);
            ApplyDestinationButtonAppearance(button);
            EnableDestinationReordering(button);
            _sidebarRows.Add(destination, button);
        }
        ArrangeSidebarChildren();
        RefreshRunningStates();
    }

    private void RefreshRunningStates()
    {
        long now = Stopwatch.GetTimestamp();
        AccumulateViewedTime(now);
        _runningDestinations.Clear();
        Destination? viewed = null;
        RefreshAppBindings();
        var occupiedHandles = _appBindings.Values.Select(window => window.Handle).ToHashSet();
        var availableExecutables = _openAppWindows.Where(window => !occupiedHandles.Contains(window.Handle))
            .Select(window => window.ExePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (Button button in SidebarButtons())
        {
            var destination = (Destination)button.Tag;
            bool selectable = destination.IsWeb
                ? _webViews.TryGetValue(destination, out WebView2? webView) && GetWebCore(webView) is not null
                : _appBindings.ContainsKey(destination) || availableExecutables.Contains(destination.ExePath);
            selectable |= destination.SecondWindow is { } second && _appBindings.ContainsKey(second);
            bool running = selectable || (!destination.IsWeb && !destination.IsEmpty && HasExecutableWindow(destination));
            bool viewing = selectable && IsViewingDestination(destination);
            if (viewing)
                viewed = destination;
            SetDestinationStatus(button, running, UpdateDestinationActivity(destination, running, viewing, now));
            if (selectable)
                _runningDestinations.Add(destination);
        }
        SetViewedDestination(viewed, viewed == _active && _secondAppHandle != IntPtr.Zero &&
            NativeMethods.GetForegroundWindow() == _secondAppHandle ? viewed?.SecondWindow : viewed);
        SyncFrameContent();
        QueueSidebarWindowPreviewRefresh();
        SaveUsageIfDue(now);
    }

    // ---------- 목적지 켜기 ----------

    private async Task ActivateAsync(Destination destination, bool allowLaunch = true)
    {
        if (_closed || !_state.Destinations.Contains(destination) || _requestedDestination == destination ||
            (!allowLaunch && destination.IsWeb && !_webViews.ContainsKey(destination) && destination.SecondWindow is null))
            return;

        if (FrameResizeGrip.IsDragging)
            FrameResizeGrip.CancelDrag();
        int version = ++_activationVersion;
        _requestedDestination = destination;
        try
        {
            if (_active != destination)
                await RememberAppInputAsync(version);
            if (!IsCurrentActivation(destination, version))
                return;
            if (destination.IsEmpty)
            {
                if (TrySwitchAwayFromApp())
                {
                    _active = destination;
                    UpdateDestinationSelection();
                    ShowEmptyDestination();
                }
            }
            else if (destination.IsWeb && (allowLaunch || _webViews.ContainsKey(destination)))
                await ActivateWebAsync(destination, version);
            else if (!destination.IsWeb)
                await ActivateAppAsync(destination, version, allowLaunch);

            if (IsCurrentActivation(destination, version) && !destination.IsEmpty)
            {
                RestoreSecondWindowForTab(destination);
                if (_active == destination)
                {
                    if (_secondAppHandle != IntPtr.Zero && !HasPrimaryWindow())
                        BringDestinationToForeground(_secondAppHandle);
                    else
                        await FocusDestinationInputAsync(destination, version);
                }
            }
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

    private async Task ActivateWebAsync(Destination destination, int version)
    {
        if (_active != destination && !TrySwitchAwayFromApp())
            return;
        _active = destination;
        UpdateDestinationSelection();
        SyncFrameContent();
        if (!_webViews.TryGetValue(destination, out var existing) || GetWebCore(existing) is null)
            ShowPlaceholder("웹 목적지를 여는 중…");
        WebView2? webView = await EnsureDestinationWebViewAsync(destination);
        if (webView is null || !IsCurrentActivation(destination, version) ||
            _active != destination || !IsCurrentWebView(destination, webView))
            return;
        SyncFrameContent();
        FrameMessage.Visibility = Visibility.Collapsed;
        BringDestinationToForeground(OwnHandle);
    }

    private readonly Dictionary<Destination, Task<WebView2?>> _webLoads = new();

    private async Task<WebView2?> EnsureDestinationWebViewAsync(Destination destination)
    {
        if (_webLoads.TryGetValue(destination, out var pending))
            return await pending;
        if (_webViews.TryGetValue(destination, out var existing))
        {
            if (GetWebCore(existing) is not null)
                return existing;
            DisposeWebView(destination, existing);
        }

        Task<WebView2?> load = CreateDestinationWebViewAsync(destination);
        _webLoads[destination] = load;
        try
        {
            return await load;
        }
        finally
        {
            if (_webLoads.TryGetValue(destination, out var current) && current == load)
                _webLoads.Remove(destination);
        }
    }

    private async Task<WebView2?> CreateDestinationWebViewAsync(Destination destination)
    {
        var webView = new WebView2 { Visibility = Visibility.Collapsed };
        _webViews[destination] = webView;
        FrameSurface.Children.Add(webView);
        webView.GotKeyboardFocus += (_, _) => _focusedWebDestination = destination;
        try
        {
            var initializationTimeout = TimeSpan.FromSeconds(15);
            _webEnvironment ??= await CoreWebView2Environment.CreateAsync(
                userDataFolder: WebView2ProfileDir).WaitAsync(initializationTimeout);
            if (!IsCurrentWebView(destination, webView))
                return null;
            await webView.EnsureCoreWebView2Async(_webEnvironment).WaitAsync(initializationTimeout);
            if (!IsCurrentWebView(destination, webView))
                return null;
            var browser = webView.CoreWebView2;
            browser.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                    Dispatcher.InvokeAsync(() => OnWebBrowserExited(destination, webView));
            };
            browser.DocumentTitleChanged += (_, _) =>
            {
                if (!IsCurrentWebView(destination, webView))
                    return;
                string title = browser.DocumentTitle;
                if (title.Length > 0 && destination.Name == HostOf(destination.Url))
                {
                    destination.Name = title;
                    SaveState();
                    RebuildIcons();
                }
            };
            browser.FaviconChanged += (_, _) => _ = UpdateFaviconAsync(destination, webView, allowFallback: true);
            browser.NavigationCompleted += (_, _) => _ = UpdateFaviconAsync(destination, webView, allowFallback: false);
            TrackWebAlerts(destination, webView, browser);
            await browser.AddScriptToExecuteOnDocumentCreatedAsync(
                WebInputMemoryScript + "\n" + ChatGptReplyObserver.Script).WaitAsync(initializationTimeout);
            if (!IsCurrentWebView(destination, webView))
                return null;
            webView.Source = new Uri(destination.Url);
            return webView;
        }
        catch (Exception ex)
        {
            if (!IsCurrentWebView(destination, webView))
                return null;
            DisposeWebView(destination, webView);
            if (_active == destination)
                ShowPlaceholder($"내장 브라우저를 열지 못했습니다.\n{ex.Message}");
            return null;
        }
    }

    private bool IsCurrentWebView(Destination destination, WebView2 view) =>
        !_closed && _webViews.TryGetValue(destination, out WebView2? current) && current == view;

    private static CoreWebView2? GetWebCore(WebView2 view)
    {
        try
        {
            return view.CoreWebView2;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private void OnWebBrowserExited(Destination destination, WebView2 view)
    {
        if (!IsCurrentWebView(destination, view))
            return;
        DisposeWebView(destination, view);
        if (_active == destination)
            ShowPlaceholder("브라우저가 종료됐습니다. 아이콘을 눌러 다시 열어 주세요.");
        RefreshRunningStates();
    }

    private void DisposeWebView(Destination destination, WebView2 view)
    {
        _webViews.Remove(destination);
        _webLoads.Remove(destination);
        _webAlertSubscriptions.Remove(destination);
        if (_focusedWebDestination == destination)
            _focusedWebDestination = null;
        FrameSurface.Children.Remove(view);
        view.Dispose();
        // 브라우저가 사라지면 그 탭의 웹 이벤트 알림도 끈다(빨간 점 해제).
        SetDestinationAttention(destination, false);
    }

    private static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : url;

    private async Task<OpenWindow?> FindOrLaunchAppAsync(Destination destination, bool allowLaunch, Func<bool> isCurrent)
    {
        OpenWindow? window = FindAppWindow(destination);
        if (window is null)
        {
            OpenWindow[] candidates = AvailableExecutableWindows(destination);
            if (candidates.Length > 0)
                return BindExecutableWindow(destination, candidates, isCurrent);
            if (HasExecutableWindow(destination))
            {
                if (allowLaunch)
                    MessageBox.Show(this, "이 실행 파일의 열린 창은 이미 연결되어 있습니다.",
                        Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }
            if (!allowLaunch)
                return null;
            if (!File.Exists(destination.ExePath))
            {
                MessageBox.Show(this, $"실행 파일을 찾을 수 없습니다.\n{destination.ExePath}",
                    Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            try
            {
                using Process? process = Process.Start(
                    new ProcessStartInfo(destination.ExePath, destination.Arguments)
                    {
                        UseShellExecute = true,
                        // 자식 앱이 설치 폴더(%LOCALAPPDATA%\TabWindow)를 작업 디렉터리로 물려받아 잡으면
                        // Velopack 업데이트가 그 폴더를 바꾸지 못한다.
                        WorkingDirectory = ProcessStartDirectory.WorkingDirectoryFor(
                            destination.ExePath, destination.WorkingDirectory),
                    });
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                MessageBox.Show(this, $"앱을 실행하지 못했습니다.\n{ex.Message}",
                    Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            // 창이 뜰 때까지 최대 10초 기다린다.
            for (int i = 0; i < 50 && window is null; i++)
            {
                await Task.Delay(200);
                if (!isCurrent())
                    return null;
                window = FindAppWindow(destination);
                if (window is null)
                {
                    candidates = AvailableExecutableWindows(destination);
                    if (candidates.Length > 0)
                        return BindExecutableWindow(destination, candidates, isCurrent);
                }
            }
        }
        if (window is null)
        {
            MessageBox.Show(this, "창이 뜨는 것을 확인하지 못했습니다. 다시 눌러 보세요.",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        return window;
    }

    private OpenWindow? BindExecutableWindow(Destination destination, OpenWindow[] candidates, Func<bool> isCurrent)
    {
        OpenWindow? window = candidates.Length == 1 ? candidates[0] : SelectExecutableWindow(destination);
        if (window is null || !isCurrent() || !CanBindWindow(destination, window))
            return null;
        _appBindings[destination] = window;
        return window;
    }

    private async Task ActivateAppAsync(Destination destination, int version, bool allowLaunch)
    {
        OpenWindow? window = await FindOrLaunchAppAsync(destination, allowLaunch,
            () => IsCurrentActivation(destination, version));
        if (window is null || !IsCurrentActivation(destination, version))
            return;

        IntPtr handle = window.Handle;
        ManagedApp? app = GetOrTrackApp(window, destination);
        if (app is null)
            return;

        bool switchingWindow = _activeAppHandle != handle;
        if (switchingWindow && !TrySwitchAwayFromApp())
            return;
        _active = destination;
        UpdateDestinationSelection();
        ShowPlaceholder(destination.DisplayName);

        bool transitionsDisabled = switchingWindow && WindowFinder.SetTransitionsDisabled(handle, true);
        _syncingApp = true;
        try
        {
            _activeAppHandle = handle;
            _parkedMinimizedWithHost.Remove(handle);
            SyncFrameContent();
            if (switchingWindow)
            {
                // 숨기거나 클로킹하지 않고 액자 바로 뒤로 내려 둔 채 크기를 맞춘 뒤,
                // 액자 앞으로 올린다.
                WindowFinder.ParkBehind(handle, OwnHandle, Topmost);
            }

            // Fit the incoming window before revealing it at its final position.
            if (!FitAppWindow(handle, GetPhysicalFrameContentBounds(destination), restore: true))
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
            if (transitionsDisabled)
                WindowFinder.SetTransitionsDisabled(handle, false);
            _syncingApp = false;
        }
        BringDestinationToForeground(handle);
    }

    private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey)
            handled = HandleDestinationHotkey(wParam);
        else if (message == NativeMethods.WM_MOUSEACTIVATE && ShouldDeferRightClickActivation(lParam))
        {
            // 앱 목적지를 액자에 띄운 상태에서 오른쪽 클릭으로 액자가 활성화되면 Windows가 액자를
            // 최상단 밴드 맨 위로 올려 액자 영역의 빈 판이 앱 화면을 덮는다(우클릭 순간 깜빡임).
            // 활성화 자체를 막아 z-order을 건드리지 않게 한다. 클릭 메시지 자체는 그대로 전달된다.
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }
        else if (message == NativeMethods.WM_ENABLE)
        {
            OnFrameEnabled(wParam != IntPtr.Zero);
            QueueSidebarWindowPreviewRefresh();
        }
        else if (message == NativeMethods.WM_WINDOWPOSCHANGING)
            RedirectFrameRaiseBehindActive(lParam);
        else if (message == NativeMethods.WM_WINDOWPOSCHANGED)
            SyncFrameWindowPositions();
        return IntPtr.Zero;
    }

    /// <summary>모달 대화상자(우리 창이 연 ShowDialog·메시지 상자·파일 대화상자)가 떠 있는 동안.</summary>
    private bool IsModalOpen => _modalDialogOpen || ComponentDispatcher.IsThreadModal;

    /// <summary>
    /// 오른쪽 클릭으로 액자가 활성화되려 할 때, 액자에 표시 중인 앱 창이 있으면 활성화를 보류한다.
    /// 활성화되면 Windows가 액자를 최상단 밴드 맨 위로 올려 액자 영역의 빈 판이 잠깐 드러난다.
    /// </summary>
    private bool ShouldDeferRightClickActivation(IntPtr lParam)
    {
        long value = lParam.ToInt64();
        int hitTest = (int)(value & 0xFFFF);
        int mouseMessage = (int)((value >> 16) & 0xFFFF);
        if (hitTest != NativeMethods.HTCLIENT ||
            (mouseMessage != NativeMethods.WM_RBUTTONDOWN && mouseMessage != NativeMethods.WM_RBUTTONDBLCLK))
            return false;
        if (_closed || IsModalOpen || WindowState == WindowState.Minimized)
            return false;
        return TryGetDisplayedActiveApp(out _);
    }

    /// <summary>액자에 실제로 표시 중인(살아 있고 보이며 최소화되지 않은 같은 프로세스의) 활성 앱 창.</summary>
    private bool TryGetDisplayedActiveApp(out IntPtr active)
    {
        active = _activeAppHandle;
        return active != IntPtr.Zero && _managedApps.TryGetValue(active, out ManagedApp? app) &&
            IsSameWindow(active, app) && NativeMethods.IsWindow(active) &&
            NativeMethods.IsWindowVisible(active) && !NativeMethods.IsIconic(active);
    }

    /// <summary>
    /// 액자가 WM_ENABLE(FALSE)로 비활성화되면 같은 스레드의 모달 대화상자(단축키 설정,
    /// 이름 바꾸기, 메시지 상자 등)가 열린 것이다. 소유자인 액자 바로 위에 끼는 대화상자는 액자에 표시 중인
    /// 앱 창에 덮이므로, 대화상자가 열려 있는 동안 앱 창을 액자 바로 뒤로 내려 대화상자가 맨 앞에 보이게 한다.
    /// 대화상자가 닫혀 액자가 다시 활성화되면 앱 창을 액자 앞으로 되돌린다.
    /// </summary>
    private void OnFrameEnabled(bool enabled)
    {
        if (enabled)
        {
            if (!_modalDialogOpen)
                return;
            _modalDialogOpen = false;
            if (_appParkedForModal)
            {
                _appParkedForModal = false;
                if (!_closed && TryGetDisplayedActiveApp(out IntPtr restored))
                    WindowFinder.KeepActiveAppInFront(restored, OwnHandle);
            }
            if (!_closed)
                KeepDisplayedAppsInFront();
            return;
        }

        _modalDialogOpen = true;
        if (!_closed && TryGetDisplayedSecondApp(out IntPtr second))
            WindowFinder.ParkBehind(second, OwnHandle, Topmost);
        if (_closed || !TryGetDisplayedActiveApp(out IntPtr active))
            return;
        if (WindowFinder.ParkBehind(active, OwnHandle, Topmost))
            _appParkedForModal = true;
    }

    /// <summary>
    /// 액자(OwnHandle)가 자기 topmost 밴드 맨 위로 올라가려 할 때(우클릭·클릭으로 활성화되는 순간 등)
    /// 그 요청을 활성 앱 창 바로 뒤로 바꿔 끼운다. 액자가 잠깐 위로 올라와 액자 영역의 빈 판이
    /// 드러나는 깜빡임을 막고, 활성 앱 창의 z-order는 건드리지 않으므로 우클릭 메뉴 팝업을 덮지 않는다.
    /// </summary>
    private void RedirectFrameRaiseBehindActive(IntPtr lParam)
    {
        IntPtr active = _activeAppHandle;
        if (TryGetDisplayedSecondApp(out IntPtr second) &&
            (!TryGetDisplayedActiveApp(out _) || WindowFinder.IsBehind(second, active)))
            active = second;
        if (_closed || IsModalOpen || _syncingApp ||
            active == IntPtr.Zero || WindowState == WindowState.Minimized)
            return;
        if (!_managedApps.TryGetValue(active, out ManagedApp? app) || !IsSameWindow(active, app) ||
            !NativeMethods.IsWindow(active) || !NativeMethods.IsWindowVisible(active) ||
            NativeMethods.IsIconic(active))
            return;
        var pos = Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(lParam);
        if ((pos.flags & NativeMethods.SWP_NOZORDER) != 0 ||
            !WindowFinder.IsTopOfBandRequest(pos.hwndInsertAfter, WindowFinder.IsTopmost(OwnHandle)) ||
            WindowFinder.IsTopmost(active) != WindowFinder.IsTopmost(OwnHandle))
            return;
        if (pos.hwndInsertAfter == active)
            return;
        pos.hwndInsertAfter = active;
        Marshal.StructureToPtr(pos, lParam, false);
    }

    private void SyncFrameWindowPositions()
    {
        SyncActiveAppWindow();
        SyncFrameContent();
        SyncParkedApps();
    }

    private bool SyncActiveAppWindow()
    {
        if (_secondAppHandle != IntPtr.Zero)
            return SyncDisplayedPair();
        IntPtr handle = _activeAppHandle;
        if (_syncingApp || _closed || handle == IntPtr.Zero || NativeMethods.IsIconic(OwnHandle) ||
            PresentationSource.FromVisual(FrameGrid) is null)
            return false;
        if (!IsSameWindow(handle, _managedApps[handle]))
        {
            _activeAppHandle = IntPtr.Zero;
            _appMinimizedWithHost = false;
            RestoreApp(handle);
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
            if (FitAppWindow(handle, GetPhysicalFrameContentBounds(_active), restore: NativeMethods.IsZoomed(handle)))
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
        if (WindowState == WindowState.Minimized)
        {
            MinimizeParkedApps();
        }
        else
        {
            RestoreParkedApps();
            SyncFrameWindowPositions();
            KeepDisplayedAppsInFront();
        }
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
        if (!IsModalOpen && SyncActiveAppWindow())
            WindowFinder.SetStacking(handle, Topmost, raise: true);
    }

    private void HandleFitFailure()
    {
        string? name = _active?.DisplayName;
        IntPtr handle = _activeAppHandle;
        _activeAppHandle = IntPtr.Zero;
        _appMinimizedWithHost = false;
        RestoreApp(handle);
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
        FrameMessage.Visibility = Visibility.Visible;
    }

    private static bool IsSameWindow(IntPtr handle, ManagedApp app) =>
        NativeMethods.GetWindowThreadProcessId(handle, out uint processId) != 0 && processId == app.ProcessId;

    private bool TrySwitchAwayFromApp()
    {
        // Give the frame focus before hiding the app that currently owns it.
        if (IsDisplayedAppHandle(NativeMethods.GetForegroundWindow()))
            BringDestinationToForeground(OwnHandle);
        if (ParkSecondWindow() && ParkActiveApp())
            return true;
        MessageBox.Show(this, "현재 앱 창을 액자 뒤로 옮길 수 없습니다. 앱을 닫거나 창을 최소화한 뒤 다시 전환해 주세요.",
            Title, MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    /// <summary>
    /// 지금 보고 있던 앱 창을 숨기지 않고 액자 바로 뒤로 내려 가린다.
    /// 숨기지 않으므로 창이 계속 그려진다.
    /// </summary>
    private bool ParkActiveApp()
    {
        IntPtr handle = _activeAppHandle;
        _activeAppHandle = IntPtr.Zero;
        if (!_managedApps.TryGetValue(handle, out ManagedApp? app) || !IsSameWindow(handle, app))
        {
            _appMinimizedWithHost = false;
            return true;
        }
        _appMinimizedWithHost = false;
        _parkedMinimizedWithHost.Remove(handle);
        return WindowFinder.ParkBehind(handle, OwnHandle, Topmost);
    }

    private void RestoreApp(IntPtr handle)
    {
        _appFits.Remove(handle);
        ForgetAppInput(handle);
        _parkedMinimizedWithHost.Remove(handle);
        if (!_managedApps.Remove(handle, out ManagedApp? app) || !IsSameWindow(handle, app))
            return;
        WindowFinder.SetStacking(handle, app.OriginalTopmost, raise: false);
        NativeMethods.SetWindowPlacement(handle, app.OriginalPlacement);
        if (app.OriginalPrevHandle != OwnHandle)
            WindowFinder.RestoreZOrder(handle, app.OriginalTopmost, app.OriginalPrevHandle);
    }

    // ---------- 등록 / 해제 ----------

    private void Register_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new RegisterWindow(() => ListBindableWindows()) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is not { } destination)
            return;

        if (dialog.SelectedWindow is { } window)
        {
            if (!CanBindWindow(destination, window))
                return;
            _appBindings.Add(destination, window);
        }
        AddDestination(destination);
    }

    private void AddDestination(Destination destination)
    {
        _state.Destinations.Add(destination);
        SaveState();
        RebuildIcons();
    }

    private void RemoveDestination(Destination destination)
    {
        if (_closed || !_state.Destinations.Contains(destination))
            return;

        MessageBoxResult answer = MessageBox.Show(this,
            $"'{destination.DisplayName}' 탭을 삭제할까요?\n기존 사용 기록은 보존됩니다.",
            Title, MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK)
            return;
        ReleaseDestinationContent(destination);
        _state.Destinations.Remove(destination);
        if (_active == destination)
        {
            _active = null;
            ShowPlaceholder(NoDestinationMessage);
        }
        SaveState();
        RebuildIcons();
    }

    private void DetachDestinationContent(Destination destination)
    {
        if (!_state.Destinations.Contains(destination) || destination.IsEmpty)
            return;

        ReleaseDestinationContent(destination);
        destination.DetachContent();
        if (_active == destination)
            ShowEmptyDestination();
        SaveState();
        RebuildIcons();
    }

    private async Task AttachDestinationContentAsync(Destination destination)
    {
        if (!_state.Destinations.Contains(destination) || !destination.IsEmpty)
            return;

        var dialog = new RegisterWindow(() => ListBindableWindows()) { Owner = this, Title = "탭에 내용 연결" };
        if (dialog.ShowDialog() != true || dialog.Result is not { } content)
            return;

        if (dialog.SelectedWindow is { } window)
        {
            if (!CanBindWindow(destination, window))
                return;
            _appBindings.Add(destination, window);
        }
        destination.AttachContent(content);
        SaveState();
        RebuildIcons();
        await ActivateAsync(destination);
    }

    private void ShowEmptyDestination() =>
        ShowPlaceholder("빈 탭입니다. 앱의 제목 표시줄을 여기에 놓아 첫 창을 추가하세요.");

    private void ReleaseDestinationContent(Destination destination)
    {
        EndDestinationUsage(destination);
        ReleaseSecondWindow(destination);
        if (_requestedDestination == destination)
        {
            _activationVersion++;
            _requestedDestination = null;
        }
        if (_webViews.TryGetValue(destination, out WebView2? webView))
            DisposeWebView(destination, webView);
        if (_active == destination)
        {
            _activeAppHandle = IntPtr.Zero;
            _appMinimizedWithHost = false;
        }
        foreach (IntPtr handle in _managedApps.Where(pair => pair.Value.Destination == destination)
                     .Select(pair => pair.Key).ToArray())
            RestoreApp(handle);
        _appBindings.Remove(destination);
        _activity.Remove(destination);
        _faviconFallbackTried.Remove(destination);
        DeleteCachedFavicon(destination);
    }

    // ---------- 창 조작 / 저장 ----------

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
            return;
        DragMove();
        SyncFrameWindowPositions();
    }

    private void Topmost_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        if (SyncActiveAppWindow())
            WindowFinder.SetStacking(_activeAppHandle, Topmost, raise: true);
        if (TryGetDisplayedSecondApp(out IntPtr second))
            WindowFinder.SetStacking(second, Topmost, raise: true);
        SyncFrameContent();
        ReparkParkedApps();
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
            string json = File.ReadAllText(StatePath);
            SavedState state = JsonSerializer.Deserialize<SavedState>(json)
                ?? throw new JsonException("Missing saved state.");
            if (state.Destinations is null || state.UsageLog is null || state.NoteLog is null ||
                state.UsageLog.Any(session => session is null) || state.NoteLog.Any(entry => entry is null))
                throw new JsonException("Missing destination or usage data.");

            // 배치창(분할 레이아웃) 기능은 제거됐다. 옛 저장 파일에 남은 layout 목적지는 걸러낸다.
            state.Destinations.RemoveAll(d =>
                string.Equals(d.Kind, "layout", StringComparison.OrdinalIgnoreCase));
            foreach (Destination d in state.Destinations)
            {
                if (d.SecondWindow is { } second)
                {
                    if (d.IsEmpty || second.IsEmpty || second.IsWeb || string.IsNullOrWhiteSpace(second.ExePath))
                        d.SecondWindow = null;
                    else
                        second.SecondWindow = null;
                }
                if (d.IsEmpty)
                    continue;
                if (d.Kind.Length == 0)
                    d.Kind = d.Url.Length > 0 ? "web" : "app";
                if (d.TitleKey.Length == 0)
                    d.TitleKey = WindowFinder.ExtractTitleKey(d.WindowTitle);
                if (d.WindowTitle.Length > 0 &&
                    string.Equals(d.Name, Path.GetFileNameWithoutExtension(d.ExePath),
                        StringComparison.OrdinalIgnoreCase))
                    d.Name = d.WindowTitle;
            }
            state.NormalizeShortcuts();
            _state = state;
        }
        catch (FileNotFoundException)
        {
        }
        catch (DirectoryNotFoundException)
        {
        }
        catch
        {
            _stateLoadFailed = true;
        }
    }

    private void ShowStateLoadError()
    {
        if (!_stateLoadFailed)
            return;

        MessageBoxResult answer = MessageBox.Show(this,
            "설정 파일을 읽지 못했습니다. 원본을 백업하고 새 설정으로 시작할까요?\n" +
            "아니요를 선택하면 원본을 그대로 두며 이번 실행의 변경 사항은 저장되지 않습니다.\n\n" + StatePath,
            "설정 불러오기 실패", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
            return;

        string backupPath = Path.Combine(StateDir, $"destinations.{Guid.NewGuid():N}.bak.json");
        try
        {
            File.Move(StatePath, backupPath);
            _stateLoadFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "설정 파일을 백업하지 못했습니다. 이번 실행의 변경 사항은 저장되지 않습니다.",
                "설정 백업 실패", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SaveState()
    {
        if (_stateLoadFailed)
            return;

        AccumulateViewedTime(Stopwatch.GetTimestamp());
        _state.Left = Left;
        _state.Top = Top;
        _state.Width = Width;
        _state.Height = Height;
        _state.SidebarFraction = SidebarColumn.Width.Value /
            (SidebarColumn.Width.Value + ContentColumn.Width.Value);
        _state.Topmost = Topmost;
        Directory.CreateDirectory(StateDir);
        string json = JsonSerializer.Serialize(_state,
            new JsonSerializerOptions { WriteIndented = true });
        string pendingPath = Path.Combine(StateDir, $"destinations.{Environment.ProcessId}.tmp");
        File.WriteAllText(pendingPath, json);
        File.Move(pendingPath, StatePath, overwrite: true);
        _usageChanged = false;
    }
}
