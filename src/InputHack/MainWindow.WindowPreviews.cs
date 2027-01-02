using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace InputHack;

public partial class MainWindow
{
    private sealed class SidebarWindowPreview(Destination source, FramePlacement region, Border surface, TextBlock placeholder)
    {
        public Destination Source { get; } = source;
        public FramePlacement Region { get; } = region;
        public Border Surface { get; } = surface;
        public TextBlock Placeholder { get; } = placeholder;
        public OpenWindow? Window { get; set; }
        public DwmThumbnail? Thumbnail { get; set; }

        public void Pause()
        {
            Thumbnail?.Dispose();
            Thumbnail = null;
            Window = null;
            Placeholder.Opacity = 1;
            AutomationProperties.SetName(Surface, "실시간 미리보기 일시 정지");
        }
    }

    private readonly List<SidebarWindowPreview> _sidebarWindowPreviews = [];
    private bool _previewRefreshQueued;

    private void AddWindowPreviewMenu(ContextMenu menu, Destination tab)
    {
        if (tab.IsEmpty || (tab.IsWeb && tab.SecondWindow is null))
            return;

        var preview = new MenuItem { Header = "실시간 미리보기" };
        if (!tab.IsWeb)
            AddSource(tab.SecondWindow is null ? "영역 지정…" : "왼쪽 창 영역 지정…", tab);
        if (tab.SecondWindow is { } second)
            AddSource("오른쪽 창 영역 지정…", second);
        if (tab.Preview is not null)
        {
            var remove = new MenuItem { Header = "미리보기 끄기" };
            remove.Click += (_, _) =>
            {
                tab.Preview = null;
                SaveState();
                RebuildIcons();
            };
            preview.Items.Add(remove);
        }
        menu.Items.Add(preview);

        void AddSource(string header, Destination source)
        {
            var option = new MenuItem { Header = header };
            option.Click += (_, _) => EditWindowPreview(tab, source);
            preview.Items.Add(option);
        }
    }

    private void EditWindowPreview(Destination tab, Destination source)
    {
        if (_closed || !_state.Destinations.Contains(tab) ||
            (source != tab && source != tab.SecondWindow) || source.GetContentId() is not { } contentId)
            return;

        if (FindAppWindow(source) is not { } window || NativeMethods.IsIconic(window.Handle) ||
            !NativeMethods.IsWindowVisible(window.Handle))
        {
            MessageBox.Show(this, "앱 창을 연 뒤 미리보기 영역을 지정해 주세요.",
                "실시간 미리보기", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        FramePlacement? currentRegion = tab.GetPreviewSource() == source ? tab.Preview?.Region : null;
        var picker = new WindowPreviewPicker(window, currentRegion) { Owner = this };
        if (picker.ShowDialog() != true || picker.Region is not { IsValid: true } region ||
            !WindowFinder.IsCurrentWindow(window))
            return;

        tab.Preview = new WindowPreview(source.Id, contentId, region);
        SaveState();
        RebuildIcons();
    }

    private Border CreateSidebarWindowPreview(Destination source, FramePlacement region, Style statusStyle)
    {
        var placeholder = new TextBlock
        {
            Text = "Ⅱ",
            FontSize = 11,
            Foreground = (Brush)FindResource("MutedTextBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var surface = new Border { Background = Brushes.Transparent, Child = placeholder };
        _sidebarWindowPreviews.Add(new SidebarWindowPreview(source, region, surface, placeholder));

        return new Border
        {
            Width = 50,
            Height = 28,
            BorderThickness = new Thickness(2),
            Background = (Brush)FindResource("PanelBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 1, 0),
            IsHitTestVisible = false,
            Style = statusStyle,
            Child = surface,
        };
    }

    private void QueueSidebarWindowPreviewRefresh()
    {
        if (_closed || _previewRefreshQueued || _sidebarWindowPreviews.Count == 0)
            return;
        _previewRefreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _previewRefreshQueued = false;
            RefreshSidebarWindowPreviews();
        });
    }

    private void RefreshSidebarWindowPreviews()
    {
        bool visible = !_closed && !_applyingUpdate && !IsModalOpen && IsVisible &&
            WindowState != WindowState.Minimized && PresentationSource.FromVisual(SidebarScrollViewer) is not null;
        var viewport = new Rect(0, 0, SidebarScrollViewer.ActualWidth, SidebarScrollViewer.ActualHeight);
        foreach (SidebarWindowPreview tile in _sidebarWindowPreviews)
        {
            if (!visible || !TryShowPreview(tile, viewport))
                tile.Pause();
        }
    }

    private bool TryShowPreview(SidebarWindowPreview tile, Rect viewport)
    {
        var surface = tile.Surface;
        if (!surface.IsVisible || surface.ActualWidth <= 0 || surface.ActualHeight <= 0 ||
            !viewport.Contains(new Rect(surface.TranslatePoint(new Point(), SidebarScrollViewer), surface.RenderSize)) ||
            !_appBindings.TryGetValue(tile.Source, out OpenWindow? window) || !WindowFinder.IsCurrentWindow(window) ||
            NativeMethods.IsIconic(window.Handle) || !NativeMethods.IsWindowVisible(window.Handle))
            return false;

        if (tile.Window is not { } old || old.Handle != window.Handle || old.ProcessId != window.ProcessId)
        {
            tile.Pause();
            tile.Window = window;
            tile.Thumbnail = DwmThumbnail.Register(OwnHandle, window.Handle);
        }
        if (tile.Thumbnail is not { } thumbnail || !thumbnail.TryGetSourceSize(out Size size))
            return false;

        Int32Rect crop = DwmThumbnail.Crop(size, tile.Region);
        Rect fitted = DwmThumbnail.Fit(new Size(crop.Width, crop.Height), new Rect(surface.RenderSize));
        if (!thumbnail.Show(DwmThumbnail.ClientRect(OwnHandle, surface, fitted), crop))
            return false;
        tile.Placeholder.Opacity = 0;
        AutomationProperties.SetName(surface, "실시간 미리보기");
        return true;
    }

    private void ClearSidebarWindowPreviews()
    {
        foreach (SidebarWindowPreview tile in _sidebarWindowPreviews)
            tile.Pause();
        _sidebarWindowPreviews.Clear();
    }
}
