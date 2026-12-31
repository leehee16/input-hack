using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace InputHack;

public partial class MainWindow
{
    /// <summary>캡처 한 번이 이보다 오래 걸리면 그 주기는 건너뛴다(숨긴 WebView2에서 완료가 안 오는 경우 대비).</summary>
    private static readonly TimeSpan AlertCaptureTimeout = TimeSpan.FromSeconds(2);

    private readonly Dictionary<Destination, AlertSampler> _alertSamplers = new();

    /// <summary>
    /// 목적지 하나의 알림 감시 상태. 모두 UI 스레드에서만 만진다.
    /// 캡처·디코딩만 백그라운드에서 하고, 결과는 Dispatcher로 돌아와 여기서 판정한다.
    /// </summary>
    private sealed class AlertSampler
    {
        public required AlertStateMachine Machine { get; init; }
        public required PixelChangeTracker Tracker { get; init; }
        public required WatchRegion Snapshot { get; init; }
        public bool InFlight { get; set; }
        /// <summary>리셋·영역 변경 때마다 올린다. 진행 중이던 캡처 결과가 뒤늦게 와도 버린다.</summary>
        public int Version { get; set; }
        public int RoiWidth { get; set; }
        public int RoiHeight { get; set; }
    }

    /// <summary>
    /// 1초 확인 때마다 알림 영역이 켜진 목적지의 ROI를 샘플링해 판정기에 넣는다.
    /// 보고 있는 목적지, 꺼진 목적지, 영역 없는 목적지, 최소화된 창·호스트는 건너뛴다.
    /// </summary>
    private void SampleAlertRegions()
    {
        if (_closed)
            return;

        // 등록 해제된 목적지의 샘플러 정리
        foreach (Destination removed in _alertSamplers.Keys.Where(d => !_state.Destinations.Contains(d)).ToList())
            RemoveAlertSampler(removed);

        bool hostMinimized = WindowState == WindowState.Minimized;
        Lazy<IReadOnlyList<OpenWindow>>? openWindows = null;
        foreach (Destination destination in _state.Destinations)
        {
            WatchRegion? region = destination.AlertRegion;
            if (hostMinimized)
            {
                // 액자가 최소화된 동안에는 캡처를 쉬고 판정 상태만 비운다(빨간 점은 유지).
                ResetAlertSamplerState(destination);
                continue;
            }
            if (region is not { Enabled: true, IsValid: true })
            {
                // 영역 없음·꺼짐 → 감시와 빨간 점 모두 해제.
                ResetAlertSampler(destination, clearAttention: true);
                continue;
            }
            if (!_runningDestinations.Contains(destination))
            {
                // 목적지가 꺼짐 → 감시와 빨간 점 모두 해제.
                ResetAlertSampler(destination, clearAttention: true);
                continue;
            }
            if (IsViewingDestination(destination))
            {
                // 보고 있는 동안은 샘플을 멈추고 판정기를 비운다. 빨간 점은 기존 viewing 처리로 꺼진다.
                ResetAlertSampler(destination, clearAttention: false);
                continue;
            }

            if (_alertSamplers.TryGetValue(destination, out AlertSampler? existing) &&
                !SameWatchRegion(existing.Snapshot, region))
                RemoveAlertSampler(destination);

            AlertSampler sampler = GetOrCreateAlertSampler(destination, region);
            if (sampler.InFlight)
                continue;

            if (destination.IsWeb)
            {
                StartWebAlertSample(destination, sampler);
            }
            else
            {
                openWindows ??= new Lazy<IReadOnlyList<OpenWindow>>(
                    () => WindowFinder.ListOpenWindows(OwnHandle));
                OpenWindow? window = FindAppWindow(destination, openWindows);
                if (window is null || !NativeMethods.IsWindowVisible(window.Handle) ||
                    NativeMethods.IsIconic(window.Handle))
                {
                    // 최소화·숨김 창은 캡처할 수 없으므로 건너뛴다.
                    ResetAlertSamplerState(destination);
                    continue;
                }
                StartAppAlertSample(sampler, window.Handle);
            }
        }
    }

    private AlertSampler GetOrCreateAlertSampler(Destination destination, WatchRegion region)
    {
        if (_alertSamplers.TryGetValue(destination, out AlertSampler? existing))
            return existing;

        // 샘플 주기(1초)·정지 시간(SettleDuration 4초, ChangedCooldown 4초)은 AlertStateMachineOptions 기본값을 쓰고,
        // 변화 임계치·연속 횟수·채널 허용치는 목적지의 감도 프리셋(Sensitivity), 알림 방식은 Mode를 따른다.
        AlertSensitivityPreset preset = AlertSensitivityPresets.Get(region.Sensitivity);
        var machine = new AlertStateMachine(new AlertStateMachineOptions
        {
            Mode = region.Mode,
            BusyThreshold = preset.BusyThreshold,
            BusySamples = preset.BusySamples,
            ChangedSamples = preset.ChangedSamples,
        });
        machine.Settled += () => OnAlertTriggered(destination);
        machine.Changed += () => OnAlertTriggered(destination);
        var sampler = new AlertSampler
        {
            Machine = machine,
            Tracker = new PixelChangeTracker { ChannelTolerance = preset.ChannelTolerance },
            Snapshot = region.Clone(),
        };
        _alertSamplers[destination] = sampler;
        return sampler;
    }

    private static bool SameWatchRegion(WatchRegion a, WatchRegion b) =>
        a.Enabled == b.Enabled && a.Mode == b.Mode && a.Sensitivity == b.Sensitivity &&
        a.X == b.X && a.Y == b.Y && a.W == b.W && a.H == b.H;

    /// <summary>판정기·추적기·진행 중 표시만 비운다(빨간 점은 그대로 둔다).</summary>
    private void ResetAlertSamplerState(Destination destination)
    {
        if (!_alertSamplers.TryGetValue(destination, out AlertSampler? sampler))
            return;
        sampler.Version++;
        sampler.InFlight = false;
        sampler.Machine.Reset();
        sampler.Tracker.Reset();
        sampler.RoiWidth = 0;
        sampler.RoiHeight = 0;
    }

    private void ResetAlertSampler(Destination destination, bool clearAttention)
    {
        ResetAlertSamplerState(destination);
        if (clearAttention && !_closed)
            SetDestinationAttention(destination, false);
    }

    /// <summary>샘플러를 버린다(영역·모드·켜짐이 바뀌었거나 목적지가 사라졌을 때). 다음 적격 주기에 새로 만든다.</summary>
    private void RemoveAlertSampler(Destination destination)
    {
        if (_alertSamplers.Remove(destination, out AlertSampler? sampler))
            sampler.Version++;
    }

    /// <summary>판정기가 Settled(또는 Changed 펄스)를 내면 빨간 점을 켠다. 보고 있으면 켜지 않는다.</summary>
    private void OnAlertTriggered(Destination destination)
    {
        if (_closed || !_state.Destinations.Contains(destination))
            return;
        if (destination.AlertRegion is not { Enabled: true, IsValid: true })
            return;
        if (WindowState == WindowState.Minimized || IsViewingDestination(destination))
            return;
        SetDestinationAttention(destination, true);
    }

    // ---------- 앱 창 캡처(PrintWindow) ----------

    private void StartAppAlertSample(AlertSampler sampler, IntPtr handle)
    {
        sampler.InFlight = true;
        int version = sampler.Version;
        WatchRegion region = sampler.Snapshot.Clone();
        _ = Task.Run(() =>
        {
            byte[]? buffer = null;
            int width = 0;
            int height = 0;
            try
            {
                buffer = WindowFrameCapturer.CaptureRoi(handle, region, out width, out height);
            }
            catch
            {
                buffer = null;
            }

            if (buffer is null || width <= 0 || height <= 0)
            {
                PostToUi(() =>
                {
                    if (_closed || version != sampler.Version)
                        return;
                    sampler.InFlight = false;
                });
                return;
            }

            PostToUi(() =>
            {
                if (_closed || version != sampler.Version)
                    return;
                sampler.InFlight = false;
                ApplyAlertSample(sampler, buffer, width, height);
            });
        });
    }

    private void PostToUi(Action action)
    {
        if (_closed)
            return;
        try
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }
        catch (InvalidOperationException)
        {
            // 앱이 닫히며 Dispatcher가 종료된 경우.
        }
        catch (TaskCanceledException)
        {
        }
    }

    // ---------- WebView2 탭 캡처 ----------

    private void StartWebAlertSample(Destination destination, AlertSampler sampler)
    {
        sampler.InFlight = true;
        int version = sampler.Version;
        WatchRegion region = sampler.Snapshot.Clone();
        _ = SampleWebAlertAsync(destination, sampler, region, version);
    }

    private async Task SampleWebAlertAsync(Destination destination, AlertSampler sampler,
        WatchRegion region, int version)
    {
        try
        {
            if (!_webViews.TryGetValue(destination, out WebView2? view))
                return;
            CoreWebView2? core = GetWebCore(view);
            if (core is null)
                return;

            byte[]? png = view.IsVisible
                ? await CaptureVisibleWebAsync(core)
                : await CaptureHiddenWebAsync(core);
            if (png is null || png.Length == 0 || _closed || version != sampler.Version)
                return;

            (byte[]? buffer, int width, int height) = await Task.Run(() => DecodeWebRoi(png, region));
            if (buffer is null || _closed || version != sampler.Version)
                return;
            ApplyAlertSample(sampler, buffer, width, height);
        }
        catch (Exception)
        {
            // 브라우저 종료·전환 중 캡처 실패는 그냥 건너뛴다(다음 주기에 다시 시도).
        }
        finally
        {
            if (version == sampler.Version)
                sampler.InFlight = false;
        }
    }

    /// <summary>
    /// 지금 보이는 WebView2는 CapturePreviewAsync로 캡처한다.
    /// 이 API는 WebView2 컨트롤이 숨겨져 있으면 완료 이벤트가 오지 않으므로(WebView2Feedback #579)
    /// 시간 제한을 두어 주기가 멈추지 않게 한다.
    /// </summary>
    private static async Task<byte[]?> CaptureVisibleWebAsync(CoreWebView2 core)
    {
        var stream = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream)
            .WaitAsync(AlertCaptureTimeout);
        return stream.ToArray();
    }

    /// <summary>
    /// 다른 탭 뒤에 숨겨진(collapsed) WebView2는 DevTools의 Page.captureScreenshot으로 그린다.
    /// 컨트롤이 보이지 않아도 렌더링 표면에서 현재 뷰포트를 PNG(base64)로 돌려준다.
    /// </summary>
    private static async Task<byte[]?> CaptureHiddenWebAsync(CoreWebView2 core)
    {
        string json = await core.CallDevToolsProtocolMethodAsync(
            "Page.captureScreenshot", "{\"format\":\"png\"}").WaitAsync(AlertCaptureTimeout);
        using JsonDocument document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("data", out JsonElement data) ||
            data.GetString() is not { Length: > 0 } base64)
            return null;
        return Convert.FromBase64String(base64);
    }

    /// <summary>PNG 전체 프레임을 디코딩해 정규화 ROI 부분만 BGRA8(위→아래, stride = Width*4)으로 잘라낸다.</summary>
    private static (byte[]? Buffer, int Width, int Height) DecodeWebRoi(byte[] png, WatchRegion region)
    {
        try
        {
            using var stream = new MemoryStream(png, writable: false);
            BitmapDecoder decoder = BitmapDecoder.Create(stream,
                BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
                return (null, 0, 0);
            BitmapSource frame = decoder.Frames[0];
            BitmapSource source = frame.Format == PixelFormats.Bgra32
                ? frame
                : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            if (!WatchRoiMapper.TryMap(region, source.PixelWidth, source.PixelHeight,
                    0, 0, source.PixelWidth, source.PixelHeight, out PixelRect roi))
                return (null, 0, 0);

            int stride = roi.Width * 4;
            var buffer = new byte[stride * roi.Height];
            source.CopyPixels(new Int32Rect(roi.X, roi.Y, roi.Width, roi.Height), buffer, stride, 0);
            return (buffer, roi.Width, roi.Height);
        }
        catch
        {
            return (null, 0, 0);
        }
    }

    // ---------- 공통: 변화율 → 판정기 ----------

    private void ApplyAlertSample(AlertSampler sampler, byte[] buffer, int width, int height)
    {
        int stride = width * 4;
        if (width != sampler.RoiWidth || height != sampler.RoiHeight)
        {
            // 캡처 크기(창 크기·DPI)가 바뀌면 이전 판정을 버리고 새 기준으로 다시 본다.
            sampler.Machine.Reset();
            sampler.RoiWidth = width;
            sampler.RoiHeight = height;
        }

        double ratio = sampler.Tracker.Update(buffer, width, height, stride, 4);
        sampler.Machine.OnSample(ratio, TimeSpan.FromMilliseconds(Environment.TickCount64));
    }
}
