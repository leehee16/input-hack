using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace InputHack;

public partial class MainWindow
{
    /// <summary>웹 파비콘 PNG 캐시 폴더. destinations.json을 불리지 않도록 가벼운 파일로 둔다.</summary>
    private static string FaviconCacheDir => Path.Combine(StateDir, "favicons");

    /// <summary>브라우저가 파비콘을 주지 못했을 때만 쓰는 최후 폴백 클라이언트.</summary>
    private static readonly HttpClient FaviconHttpClient = CreateFaviconHttpClient();

    /// <summary>이번 실행에서 이미 Google 파비콘 폴백을 시도한 목적지. 같은 사이트에 반복 요청하지 않는다.</summary>
    private readonly HashSet<Destination> _faviconFallbackTried = new();

    static MainWindow()
    {
        // 일부 사이트는 브라우저가 아닌 클라이언트를 막는다. 도구 이름(Pickle 등)은 절대 넣지 않는다.
        FaviconHttpClient.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
    }

    private static HttpClient CreateFaviconHttpClient() => new() { Timeout = TimeSpan.FromSeconds(5) };

    private ImageSource? GetDestinationIcon(Destination destination)
    {
        if (destination.CustomIconPng is { } data)
        {
            try
            {
                using var stream = new MemoryStream(Convert.FromBase64String(data));
                return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            catch (Exception ex) when (ex is FormatException or FileFormatException or NotSupportedException)
            {
                // Fall back to the default icon for unreadable saved images.
            }
        }

        if (destination.IsEmpty)
            return null;
        if (!destination.IsWeb)
            return WindowFinder.GetExeIcon(destination.ExePath);

        // 탭을 아직 열지 않았어도 디스크 캐시에서 바로 보여 준다. 없으면 첫 글자 폴백.
        return LoadCachedFavicon(destination);
    }

    private static string FaviconCachePath(Destination destination) =>
        Path.Combine(FaviconCacheDir, $"{destination.Id:N}.png");

    private static ImageSource? LoadCachedFavicon(Destination destination)
    {
        try
        {
            string path = FaviconCachePath(destination);
            if (!File.Exists(path))
                return null;
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0)
                return null;
            using var stream = new MemoryStream(bytes);
            return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or
            FileFormatException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// WebView2가 이미 렌더링·캐시해 둔 파비콘을 PNG로 받아(GetFaviconAsync) 96×96 이하로 줄여 캐시하고
    /// 사이드바 아이콘에 바로 적용한다. SVG 파비콘·로그인·403/Cloudflare 사이트도 브라우저가 가진
    /// 이미지를 그대로 쓰므로 실패하지 않는다.
    /// <paramref name="allowFallback"/>가 true(FaviconChanged)일 때만, 받은 PNG가 없으면 목적지마다
    /// 한 번 Google 파비콘 서비스를 조용히 시도한다.
    /// </summary>
    private async Task UpdateFaviconAsync(Destination destination, WebView2 webView, bool allowFallback)
    {
        if (!IsCurrentWebView(destination, webView) || destination.CustomIconPng is not null)
            return;
        CoreWebView2? browser = GetWebCore(webView);
        if (browser is null)
            return;

        byte[]? png = null;
        try
        {
            using Stream? stream = await browser.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (stream is not null)
                png = ReadStreamBytes(stream);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or NotImplementedException or
            NotSupportedException or IOException)
        {
            // 오래된 런타임이거나 브라우저가 닫히는 중이면 파비콘 없이 아래 폴백으로 넘어간다.
        }

        if (!IsCurrentWebView(destination, webView) || destination.CustomIconPng is not null)
            return;

        if (png is { Length: > 0 })
        {
            ApplyFaviconPng(destination, png);
            return;
        }

        if (allowFallback && destination.IsWeb && _faviconFallbackTried.Add(destination))
            await TryFetchFallbackFaviconAsync(destination);
    }

    private static byte[] ReadStreamBytes(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>파비콘 이미지 바이트를 96×96 이하로 맞춰 캐시 파일에 저장하고 사이드바에 적용한다.</summary>
    private void ApplyFaviconPng(Destination destination, byte[] imageBytes)
    {
        if (_closed || !_state.Destinations.Contains(destination))
            return;
        try
        {
            byte[]? png = NormalizeFaviconPng(imageBytes);
            if (png is null)
                return;

            Directory.CreateDirectory(FaviconCacheDir);
            string path = FaviconCachePath(destination);
            string pending = $"{path}.{Environment.ProcessId}.tmp";
            File.WriteAllBytes(pending, png);
            File.Move(pending, path, overwrite: true);

            if (destination.CustomIconPng is not null || !_iconImages.TryGetValue(destination, out Image? image))
                return;
            using var stream = new MemoryStream(png);
            image.Source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or
            FileFormatException or NotSupportedException or ArgumentException)
        {
            // 캐시 실패가 사이드바 표시를 막지 않게 한다.
        }
    }

    /// <summary>받은 이미지를 96×96 이하 PNG로 정리한다. 디코딩할 수 없으면 null.</summary>
    private static byte[]? NormalizeFaviconPng(byte[] imageBytes)
    {
        try
        {
            using var input = new MemoryStream(imageBytes);
            BitmapDecoder decoder = BitmapDecoder.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            BitmapFrame frame = decoder.Frames[0];
            int width = frame.PixelWidth;
            int height = frame.PixelHeight;
            if (width <= 0 || height <= 0)
                return null;

            input.Position = 0;
            var thumbnail = new BitmapImage();
            thumbnail.BeginInit();
            thumbnail.StreamSource = input;
            thumbnail.CacheOption = BitmapCacheOption.OnLoad;
            if (width > 96 || height > 96)
            {
                if (width >= height)
                    thumbnail.DecodePixelWidth = 96;
                else
                    thumbnail.DecodePixelHeight = 96;
            }
            thumbnail.EndInit();

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(thumbnail));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch (Exception ex) when (ex is IOException or FormatException or NotSupportedException or
            FileFormatException or ArgumentException or InvalidOperationException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>최후 폴백: Google 파비콘 서비스에서 64px PNG를 받아 캐시한다. 실패하면 조용히 첫 글자를 유지한다.</summary>
    private async Task TryFetchFallbackFaviconAsync(Destination destination)
    {
        if (!Uri.TryCreate(destination.Url, UriKind.Absolute, out Uri? address) ||
            string.IsNullOrWhiteSpace(address.Host))
            return;
        try
        {
            string requestUrl = $"https://www.google.com/s2/favicons?sz=64&domain={Uri.EscapeDataString(address.Host)}";
            using HttpResponseMessage response = await FaviconHttpClient.GetAsync(
                requestUrl, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode)
                return;
            byte[] bytes = await response.Content.ReadAsByteArrayAsync();
            if (_closed || bytes.Length == 0 || destination.CustomIconPng is not null)
                return;
            ApplyFaviconPng(destination, bytes);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or
            InvalidOperationException)
        {
            // 실패하면 첫 글자 아이콘을 그대로 둔다.
        }
    }

    private void DeleteCachedFavicon(Destination destination)
    {
        _faviconFallbackTried.Remove(destination);
        try
        {
            string path = FaviconCachePath(destination);
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 캐시 정리는 최선껏 한다.
        }
    }

    private ContextMenu CreateDestinationMenu(Destination destination)
    {
        var menu = new ContextMenu();
        // 맨 위에 대상 탭 이름을 보여 줘, 지금 보고 있는 탭과 다른 아이콘을 우클릭해도 누구 메뉴인지 알 수 있다.
        string headerName = string.IsNullOrWhiteSpace(destination.DisplayName) ? "(이름 없음)" : destination.DisplayName;
        menu.Items.Add(new MenuItem
        {
            Header = headerName,
            IsEnabled = false,
            FontWeight = FontWeights.SemiBold,
        });
        menu.Items.Add(new Separator());
        var content = new MenuItem { Header = destination.IsEmpty ? "내용 연결…" : "내용 등록 해제" };
        content.Click += async (_, _) =>
        {
            if (destination.IsEmpty)
                await AttachDestinationContentAsync(destination);
            else
                DetachDestinationContent(destination);
        };
        menu.Items.Add(content);
        menu.Items.Add(new Separator());
        var rename = new MenuItem { Header = "탭 이름 바꾸기…" };
        rename.Click += (_, _) => RenameDestination(destination);
        menu.Items.Add(rename);
        var change = new MenuItem { Header = "아이콘 이미지 변경…" };
        change.Click += (_, _) => ChangeDestinationIcon(destination);
        menu.Items.Add(change);
        if (destination.CustomName is not null)
        {
            var resetName = new MenuItem { Header = "기본 이름으로 복원" };
            resetName.Click += (_, _) => SetDestinationName(destination, null);
            menu.Items.Add(resetName);
        }
        if (destination.CustomIconPng is not null)
        {
            var resetIcon = new MenuItem { Header = "기본 아이콘으로 복원" };
            resetIcon.Click += (_, _) => SetCustomDestinationIcon(destination, null);
            menu.Items.Add(resetIcon);
        }

        menu.Items.Add(new Separator());
        var placement = new MenuItem { Header = "액자 안 위치·크기 편집…", IsEnabled = destination.SecondWindow is null };
        placement.Click += (_, _) => EditFramePlacement(destination);
        menu.Items.Add(placement);
        var size = new MenuItem { Header = "액자 안 표시 크기", IsEnabled = destination.SecondWindow is null };
        foreach (int percent in new[] { 100, 85, 70, 55 })
        {
            var option = new MenuItem
            {
                Header = $"{percent}%",
                IsCheckable = true,
                IsChecked = destination.FramePlacement is not { IsValid: true } &&
                    destination.FrameScalePercent == percent,
            };
            option.Click += (_, _) => ChangeFrameScale(destination, percent);
            size.Items.Add(option);
        }
        menu.Items.Add(size);
        if (CanAddSecondWindow(destination))
        {
            var addWindow = new MenuItem { Header = "창 추가…" };
            addWindow.Click += async (_, _) => await AddSecondWindowFromMenuAsync(destination);
            menu.Items.Add(addWindow);
        }
        else if (destination.SecondWindow is not null)
        {
            var reopenWindow = new MenuItem { Header = "두 번째 창 다시 보기" };
            reopenWindow.Click += async (_, _) => await ActivateAsync(destination, allowLaunch: false);
            menu.Items.Add(reopenWindow);
            var detachWindow = new MenuItem { Header = "두 번째 창 빼기" };
            detachWindow.Click += (_, _) =>
            {
                ReleaseSecondWindow(destination);
                SyncFrameWindowPositions();
                SaveState();
                RebuildIcons();
            };
            menu.Items.Add(detachWindow);
        }
        var groups = new MenuItem { Header = "사이드바에서 옮기기" };
        foreach (var (group, name) in new[]
                 {
                     (SidebarGroup.Top, "위쪽"), (SidebarGroup.Middle, "가운데"), (SidebarGroup.Bottom, "아래쪽"),
                 })
        {
            var option = new MenuItem { Header = name, IsEnabled = SidebarGroupLayout.GroupOf(destination) != group };
            option.Click += (_, _) => MoveDestination(destination, group, anchor: null, after: true);
            groups.Items.Add(option);
        }
        menu.Items.Add(groups);
        AddWebEventAlertsMenuItem(menu, destination);
        AddWindowPreviewMenu(menu, destination);
        if (!destination.IsWeb && !destination.IsEmpty)
        {
            var reconnect = new MenuItem { Header = "창 다시 연결…" };
            reconnect.Click += async (_, _) => await ReconnectAppWindowAsync(destination);
            menu.Items.Add(reconnect);
        }

        var close = new MenuItem { Header = "탭 닫기" };
        menu.Opened += (_, _) => close.IsEnabled = CanCloseDestination(destination);
        close.Click += (_, _) => CloseDestination(destination);
        menu.Items.Add(new Separator());
        menu.Items.Add(close);
        var delete = new MenuItem { Header = "탭 삭제…" };
        delete.Click += (_, _) => RemoveDestination(destination);
        menu.Items.Add(delete);
        return menu;
    }

    private void ChangeDestinationIcon(Destination destination)
    {
        var dialog = new OpenFileDialog
        {
            Title = "목적지 아이콘 이미지 선택",
            Filter = "이미지 파일|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.tif;*.tiff",
        };
        if (dialog.ShowDialog(this) != true)
            return;

        string encoded;
        try
        {
            using var input = File.OpenRead(dialog.FileName);
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            BitmapFrame frame = decoder.Frames[0];
            int width = frame.PixelWidth;
            int height = frame.PixelHeight;
            input.Position = 0;

            var thumbnail = new BitmapImage();
            thumbnail.BeginInit();
            thumbnail.StreamSource = input;
            thumbnail.CacheOption = BitmapCacheOption.OnLoad;
            if (width >= height)
                thumbnail.DecodePixelWidth = Math.Min(width, 96);
            else
                thumbnail.DecodePixelHeight = Math.Min(height, 96);
            thumbnail.EndInit();

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(thumbnail));
            using var output = new MemoryStream();
            encoder.Save(output);
            encoded = Convert.ToBase64String(output.ToArray());
        }
        catch (Exception ex) when (ex is IOException or FormatException or NotSupportedException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"이미지를 열 수 없습니다.\n{ex.Message}", Title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetCustomDestinationIcon(destination, encoded);
    }

    private void SetCustomDestinationIcon(Destination destination, string? encoded)
    {
        destination.CustomIconPng = encoded;
        SaveState();
        RebuildIcons();
    }
}
