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
    /// <summary>액자 최소화로 잠시 SW_HIDE한, 뒤에 가려 둔 앱 창들. 액자를 복원하면 다시 액자 뒤로 돌려놓는다.</summary>
    private readonly HashSet<IntPtr> _parkedHiddenWithHost = new();
    /// <summary>액자가 비활성화(WM_ENABLE FALSE)되어 같은 스레드의 모달 대화상자가 열려 있는 동안.</summary>
    private bool _modalDialogOpen;
    /// <summary>모달이지만 반투명 오버레이(알림 영역 지정)라 액자 영역의 앱 화면을 그대로 보여 줘야 하는 동안.</summary>
    private bool _transparentModalOverlay;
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
        AddHandler(Keyboard.GotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler((_, _) => PublishDirectKeyTargets()), handledEventsToo: true);
        AddHandler(Keyboard.LostKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler((_, _) => PublishDirectKeyTargets()), handledEventsToo: true);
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
            EnforceParkedApps();
            SampleAlertRegions();
        };
        _pollTimer.Start();
        SourceInitialized += async (_, _) =>
        {
            HwndSource.FromHwnd(OwnHandle).AddHook(WindowMessage);
            InitializeDestinationShortcuts();
            if (!await UpdateDirectKeysModeAsync(_state.DirectKeysEnabled) && !_closed)
                MessageBox.Show(this, "숫자와 Tab 전환을 켜지 못했습니다.", Title,
                    MessageBoxButton.OK, MessageBoxImage.Information);
        };
        FrameGrid.SizeChanged += (_, _) => SyncFrameWindowPositions();
        DpiChanged += (_, _) =>
        {
            _appFits.Clear();
            Dispatcher.InvokeAsync(SyncFrameWindowPositions, DispatcherPriority.Loaded);
        };
        StateChanged += (_, _) => SyncHostWindowState();
        Activated += (_, _) =>
        {
            // 우클릭 등으로 액자가 활성화될 때 활성 앱 창을 위로 올리는 대신 액자를 앱 창 바로 뒤로 내린다.
            // 앱 창을 HWND_TOPMOST로 올리면 열린 우클릭 메뉴 팝업을 덮을 수 있고,
            // 액자가 위로 올라온 순간 액자 영역의 빈 판이 드러나 보인다.
            // 모달 대화상자가 떠 있는 동안에는 앱 창을 액자 뒤로 내려 둔 상태를 유지한다(대화상자를 덮지 않게).
            if (!IsModalOpen && SyncActiveAppWindow())
                WindowFinder.KeepActiveAppInFront(_activeAppHandle, OwnHandle);
            SyncTiledLayout();
            if (IsModalOpen)
                return;
            // Windows가 활성화 처리 뒤에 액자를 밴드 맨 위로 올리는 경우까지 한 박자 뒤에 다시 맞춘다.
            Dispatcher.InvokeAsync(() =>
            {
                if (!_closed && !IsModalOpen && _activeAppHandle != IntPtr.Zero)
                    WindowFinder.KeepActiveAppInFront(_activeAppHandle, OwnHandle);
            }, DispatcherPriority.Loaded);
        };
        Closing += (_, _) => SaveState();
        Loaded += async (_, _) => await InitializeUpdatesAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            _updateLifetime.Cancel();
            _updateTimer.Stop();
            _alertSamplers.Clear();
            DisposeDestinationShortcuts();
            RemoveDirectKeyHook();
            _pollTimer.Stop();
            _webAlertTimer?.Stop();
            foreach (IntPtr handle in _managedApps.Keys.ToArray())
                RestoreApp(handle);
        };
    }

    private IntPtr OwnHandle => new WindowInteropHelper(this).Handle;

    // ---------- 아이콘 줄 ----------

    private void RebuildIcons()
    {
        var previousOrder = IconStack.Children.OfType<Button>()
            .Select(button => (Destination)button.Tag).ToList();
        IconStack.Children.Clear();
        _sidebarRows.Clear();
        _iconImages.Clear();
        _keyLabels.Clear();
        _activityLabels.Clear();
        _state.Destinations = _state.Destinations.OrderByDescending(destination => destination.InTabGroup).ToList();
        var divider = CreateTabGroupDivider();
        _sidebarDivider = divider;
        bool keepOrder = IsTabSequenceActive(Environment.TickCount64) || _draggedDestination is not null;
        var destinations = keepOrder
            ? previousOrder.Where(_state.Destinations.Contains).Concat(_state.Destinations).Distinct()
                .OrderByDescending(destination => destination.InTabGroup)
            : _state.Destinations.AsEnumerable();
        foreach (Destination destination in destinations)
        {
            if (!destination.InTabGroup && divider.Parent is null)
                IconStack.Children.Add(divider);
            _iconImages[destination] = new Image
            {
                Source = GetDestinationIcon(destination),
            };

            string alertTooltip = destination.UsesWebEventAlerts ? "\n웹 이벤트 알림 · 켜짐"
                : destination.AlertRegion is { } region
                ? $"\n알림 영역 지정됨 · {(region.Enabled ? "켜짐" : "꺼짐")} · " +
                  (region.Mode == AlertMode.Changed ? "바뀔 때 알림" : "정지하면 알림") +
                  $" · 감도 {AlertSensitivityPresets.Get(region.Sensitivity).Name}"
                : "";
            var button = new Button
            {
                Tag = destination,
                ToolTip = (destination.IsWeb
                    ? $"{destination.DisplayName}\n{destination.Url}\n오른쪽 클릭: 목적지 메뉴"
                    : $"{destination.DisplayName}\n{destination.ExePath}\n오른쪽 클릭: 목적지 메뉴") + alertTooltip,
                Cursor = Cursors.Hand,
            };
            button.Click += async (_, _) =>
            {
                ResetTabSequence();
                await ActivateAsync(destination);
            };
            button.ContextMenu = CreateDestinationMenu(destination);
            ApplyDestinationButtonAppearance(button);
            EnableDestinationReordering(button);
            _sidebarRows.Add(destination, button);
            IconStack.Children.Add(button);
        }
        if (divider.Parent is null)
            IconStack.Children.Add(divider);
        UpdateDestinationSelection();
        RefreshRunningStates();
    }

    private void RefreshRunningStates()
    {
        long now = Stopwatch.GetTimestamp();
        AccumulateViewedTime(now);
        _runningDestinations.Clear();
        Destination? viewed = null;
        var openWindows = new Lazy<IReadOnlyList<OpenWindow>>(() => WindowFinder.ListOpenWindows(OwnHandle));
        var runningItems = _state.Destinations.Where(destination =>
            destination.IsWeb
                ? _webViews.TryGetValue(destination, out WebView2? webView) && GetWebCore(webView) is not null
                : FindAppWindow(destination, openWindows) is not null).ToHashSet();
        foreach (object child in IconStack.Children)
        {
            if (child is Button button && button.Tag is Destination destination)
            {
                bool running = runningItems.Contains(destination);
                bool viewing = running && IsViewingDestination(destination);
                if (viewing)
                    viewed = destination;
                SetDestinationStatus(button, running, UpdateDestinationActivity(destination, running, viewing, now));
                if (running)
                    _runningDestinations.Add(destination);
            }
        }
        UpdateSidebarOrderAndNumbers();
        SetViewedDestination(viewed);
        RefreshTiledLayout();
        SaveUsageIfDue(now);
    }

    // ---------- 목적지 켜기 ----------

    private async Task ActivateAsync(Destination destination, bool allowLaunch = true)
    {
        if (_requestedDestination == destination ||
            (!allowLaunch && destination.IsWeb && !_webViews.ContainsKey(destination)))
            return;

        int version = ++_activationVersion;
        _requestedDestination = destination;
        try
        {
            if (_active != destination)
                await RememberAppInputAsync(version);
            if (!IsCurrentActivation(destination, version))
                return;
            if (destination.IsWeb)
                await ActivateWebAsync(destination);
            else
                await ActivateAppAsync(destination, version, allowLaunch);
            if (IsCurrentActivation(destination, version))
            {
                RefreshRunningStates();
                if (_active == destination)
                    await FocusDestinationInputAsync(destination, version);
            }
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
        RefreshTiledLayout();
        if (!_webViews.TryGetValue(destination, out var existing) || GetWebCore(existing) is null)
            ShowPlaceholder("웹 목적지를 여는 중…");
        WebView2? webView = await EnsureDestinationWebViewAsync(destination);
        if (webView is null || _closed || _active != destination)
            return;
        SyncTiledLayout();
        FrameMessage.Visibility = Visibility.Collapsed;
        BringDestinationToForeground(OwnHandle);
        if (NativeMethods.GetForegroundWindow() == OwnHandle)
            webView.Focus();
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
            _webLoads.Remove(destination);
        }
    }

    private async Task<WebView2?> CreateDestinationWebViewAsync(Destination destination)
    {
        var webView = new WebView2 { Visibility = Visibility.Collapsed };
        _webViews[destination] = webView;
        FrameSurface.Children.Add(webView);
        webView.GotKeyboardFocus += (_, _) => _focusedWebTile = destination;
        try
        {
            var initializationTimeout = TimeSpan.FromSeconds(15);
            _webEnvironment ??= await CoreWebView2Environment.CreateAsync(
                userDataFolder: WebView2ProfileDir).WaitAsync(initializationTimeout);
            if (_closed || !_webViews.ContainsKey(destination))
                return null;
            await webView.EnsureCoreWebView2Async(_webEnvironment).WaitAsync(initializationTimeout);
            if (_closed || !_webViews.ContainsKey(destination))
                return null;
            var browser = webView.CoreWebView2;
            browser.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                    Dispatcher.InvokeAsync(() => OnWebBrowserExited(destination, webView));
            };
            browser.DocumentTitleChanged += (_, _) =>
            {
                string title = browser.DocumentTitle;
                if (title.Length > 0 && destination.Name == HostOf(destination.Url))
                {
                    destination.Name = title;
                    SaveState();
                    RebuildIcons();
                }
            };
            browser.FaviconChanged += (_, _) => UpdateFavicon(destination, webView);
            TrackWebEditorFocus(destination, webView, browser);
            TrackWebAlerts(destination, webView, browser);
            await browser.AddScriptToExecuteOnDocumentCreatedAsync(
                WebInputMemoryScript + "\n" + WebReplyObserverScript).WaitAsync(initializationTimeout);
            if (_closed || !_webViews.ContainsKey(destination))
                return null;
            webView.Source = new Uri(destination.Url);
            return webView;
        }
        catch (Exception ex)
        {
            if (_webViews.TryGetValue(destination, out var failedView) && failedView == webView)
                DisposeWebView(destination, webView);
            if (!_closed && _active == destination)
                ShowPlaceholder($"내장 브라우저를 열지 못했습니다.\n{ex.Message}");
            return null;
        }
    }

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
        if (_closed || !_webViews.TryGetValue(destination, out WebView2? current) || current != view)
            return;
        DisposeWebView(destination, view);
        if (_active == destination)
            ShowPlaceholder("브라우저가 종료됐습니다. 아이콘을 눌러 다시 열어 주세요.");
        RefreshRunningStates();
    }

    private void DisposeWebView(Destination destination, WebView2 view)
    {
        _webViews.Remove(destination);
        UpdateWebEditorFocus(destination, false);
        _webAlertSubscriptions.Remove(destination);
        FrameSurface.Children.Remove(view);
        view.Dispose();
        // 브라우저가 사라지면 그 탭의 알림 감시 상태도 버린다(빨간 점 해제).
        ResetAlertSampler(destination, clearAttention: true);
    }

    private void UpdateFavicon(Destination destination, WebView2 webView)
    {
        if (destination.CustomIconPng is null && _iconImages.TryGetValue(destination, out Image? image))
            image.Source = GetFavicon(GetWebCore(webView)?.FaviconUri);
    }

    private static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : url;

    private OpenWindow? FindAppWindow(Destination destination, Lazy<IReadOnlyList<OpenWindow>>? openWindows = null)
    {
        foreach ((IntPtr handle, ManagedApp app) in _managedApps)
        {
            if (app.Destination == destination && IsSameWindow(handle, app))
                return new OpenWindow(handle, destination.WindowTitle, destination.ExePath, app.ProcessId);
        }
        return WindowFinder.FindDestination(destination, openWindows?.Value ?? WindowFinder.ListOpenWindows(OwnHandle));
    }

    private async Task<OpenWindow?> FindOrLaunchAppAsync(Destination destination, bool allowLaunch, Func<bool> isCurrent)
    {
        OpenWindow? window = FindAppWindow(destination);
        if (window is null)
        {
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
                    new ProcessStartInfo(destination.ExePath, destination.Arguments) { UseShellExecute = true });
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
        _managedApps[handle] = app with { Destination = destination };
        _active = destination;
        UpdateDestinationSelection();
        ShowPlaceholder(destination.DisplayName);

        bool transitionsDisabled = switchingWindow && WindowFinder.SetTransitionsDisabled(handle, true);
        _syncingApp = true;
        try
        {
            _activeAppHandle = handle;
            _parkedHiddenWithHost.Remove(handle);
            RefreshTiledLayout();
            if (switchingWindow)
            {
                // 숨기거나 클로킹하지 않고 액자 바로 뒤로 내려 둔 채 크기를 맞춘 뒤,
                // 액자 앞으로 올린다(클로킹된 창은 DWM이 그리지 않아 화면 캡처가 검게 나온다).
                WindowFinder.ParkBehind(handle, OwnHandle, Topmost);
            }

            // Fit the incoming window before revealing it at its final position.
            if (!FitAppWindow(handle, GetPhysicalTileBounds(destination), restore: true))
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
            OnFrameEnabled(wParam != IntPtr.Zero);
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
    /// 액자가 WM_ENABLE(FALSE)로 비활성화되면 같은 스레드의 모달 대화상자(단축키 설정, 알림 영역 지정,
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
            return;
        }

        _modalDialogOpen = true;
        // 알림 영역 지정 오버레이는 반투명이라 뒤의 앱 화면이 그대로 보여야 한다(오버레이 자체가 Topmost로 맨 위에 뜬다).
        if (_transparentModalOverlay || _closed || !TryGetDisplayedActiveApp(out IntPtr active))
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
        if (_closed || IsModalOpen || _syncingApp || active == IntPtr.Zero || WindowState == WindowState.Minimized)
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
        SyncTiledLayout();
        SyncParkedApps();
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
            _appFits.Remove(handle);
            ForgetAppInput(handle);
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
            if (FitAppWindow(handle, GetPhysicalTileBounds(_active), restore: NativeMethods.IsZoomed(handle)))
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
            HideParkedApps();
        }
        else
        {
            SyncTiledLayout();
            ShowParkedApps();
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
        if (!ParkActiveApp())
        {
            _activeAppHandle = IntPtr.Zero;
            RestoreApp(handle);
        }
        else if (handle != IntPtr.Zero && _managedApps.TryGetValue(handle, out ManagedApp? failed) &&
                 IsSameWindow(handle, failed) && NativeMethods.IsWindowVisible(handle) &&
                 !NativeMethods.IsIconic(handle))
        {
            // 액자에 맞지 않는(액자보다 큰) 창은 뒤에 두어도 가장자리가 드러나므로 맞출 수 있을 때까지 숨긴다.
            NativeMethods.ShowWindow(handle, NativeMethods.SW_HIDE);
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
        FrameMessage.Visibility = Visibility.Visible;
    }

    private static bool IsSameWindow(IntPtr handle, ManagedApp app) =>
        NativeMethods.GetWindowThreadProcessId(handle, out uint processId) != 0 && processId == app.ProcessId;

    private bool TrySwitchAwayFromApp()
    {
        // Give the frame focus before hiding the app that currently owns it.
        if (_activeAppHandle != IntPtr.Zero && NativeMethods.GetForegroundWindow() == _activeAppHandle)
            BringDestinationToForeground(OwnHandle);
        if (ParkActiveApp())
            return true;
        MessageBox.Show(this, "현재 앱 창을 액자 뒤로 옮길 수 없습니다. 앱을 닫거나 창을 최소화한 뒤 다시 전환해 주세요.",
            Title, MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    /// <summary>
    /// 지금 보고 있던 앱 창을 숨기지 않고 액자 바로 뒤로 내려 가린다.
    /// 숨기지 않으므로 창이 계속 그려져 화면 캡처(지정 영역 감시)가 살아 있다.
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
        _parkedHiddenWithHost.Remove(handle);
        return WindowFinder.ParkBehind(handle, OwnHandle, Topmost);
    }

    private void RestoreApp(IntPtr handle)
    {
        _appFits.Remove(handle);
        ForgetAppInput(handle);
        _parkedHiddenWithHost.Remove(handle);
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
        if (ChooseDestination() is { } destination)
        {
            _state.Destinations.Add(destination);
            SaveState();
            RebuildIcons();
        }
    }

    private Destination? ChooseDestination()
    {
        var dialog = new RegisterWindow(OwnHandle) { Owner = this };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    private void RemoveDestination(Destination destination)
    {
        MessageBoxResult answer = MessageBox.Show(this,
            $"'{destination.DisplayName}' 등록을 해제할까요?",
            Title, MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK)
            return;
        if (_webViews.TryGetValue(destination, out WebView2? webView))
            DisposeWebView(destination, webView);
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
        _activity.Remove(destination);
        RemoveAlertSampler(destination);
        SaveState();
        RebuildIcons();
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
        SyncTiledLayout();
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
            if (File.Exists(StatePath))
            {
                string json = File.ReadAllText(StatePath);
                _state = JsonSerializer.Deserialize<SavedState>(json) ?? new SavedState();
                // 배치창(분할 레이아웃) 기능은 제거됐다. 옛 저장 파일에 남은 layout 목적지는 걸러낸다.
                _state.Destinations.RemoveAll(d =>
                    string.Equals(d.Kind, "layout", StringComparison.OrdinalIgnoreCase));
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
                    // 범위 밖 좌표·0 이하 크기 같은 무효한 알림 영역은 지운다(옛 파일은 필드가 없어 null).
                    d.AlertRegion = WatchRegion.Normalize(d.AlertRegion);
                }
                // 단축키 설정이 없거나 잘못된 옛 파일·값은 기본값(Ctrl + . / Ctrl + ,)으로 되돌린다.
                _state.NormalizeShortcuts();
            }
        }
        catch
        {
            _state = new SavedState();
        }
    }

    private void SaveState()
    {
        AccumulateViewedTime(Stopwatch.GetTimestamp());
        _state.Left = Left;
        _state.Top = Top;
        _state.Width = Width;
        _state.Height = Height;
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
