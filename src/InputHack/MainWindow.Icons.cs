using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace InputHack;

public partial class MainWindow
{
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

        if (!destination.IsWeb)
            return WindowFinder.GetExeIcon(destination.ExePath);

        return _webViews.TryGetValue(destination, out var webView)
            ? GetFavicon(GetWebCore(webView)?.FaviconUri)
            : null;
    }

    private static ImageSource? GetFavicon(string? uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out Uri? address))
            return null;
        try
        {
            return new BitmapImage(address);
        }
        catch (Exception ex) when (ex is IOException or FormatException or NotSupportedException)
        {
            return null;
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
        var rename = new MenuItem { Header = "탭 이름 바꾸기…" };
        rename.Click += (_, _) => RenameDestination(destination);
        var resetName = new MenuItem { Header = "기본 이름으로 복원", IsEnabled = destination.CustomName is not null };
        resetName.Click += (_, _) => SetDestinationName(destination, null);
        var change = new MenuItem { Header = "아이콘 이미지 변경…" };
        change.Click += (_, _) => ChangeDestinationIcon(destination);
        var reset = new MenuItem { Header = "기본 아이콘으로 복원", IsEnabled = destination.CustomIconPng is not null };
        reset.Click += (_, _) => SetCustomDestinationIcon(destination, null);
        var remove = new MenuItem { Header = "등록 해제" };
        remove.Click += (_, _) => RemoveDestination(destination);
        var moveGroup = new MenuItem { Header = destination.InTabGroup ? "Tab 전환 그룹에서 빼기" : "Tab 전환 그룹에 넣기" };
        moveGroup.Click += (_, _) => MoveToTabGroup(destination, !destination.InTabGroup);
        var size = new MenuItem { Header = "칸 안에서 표시 크기" };
        foreach (int percent in new[] { 100, 85, 70, 55 })
        {
            var option = new MenuItem
            {
                Header = $"{percent}%",
                IsCheckable = true,
                IsChecked = destination.FrameScalePercent == percent,
            };
            option.Click += (_, _) => ChangeFrameScale(destination, percent);
            size.Items.Add(option);
        }
        menu.Items.Add(rename);
        menu.Items.Add(resetName);
        menu.Items.Add(new Separator());
        menu.Items.Add(change);
        menu.Items.Add(reset);
        menu.Items.Add(moveGroup);
        menu.Items.Add(size);
        menu.Items.Add(new Separator());
        AddAlertMenuItems(menu, destination);
        menu.Items.Add(new Separator());
        menu.Items.Add(remove);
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
