using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shapes;

namespace InputHack;

/// <summary>
/// 목적지가 표시된 액자 영역 위에 덮는 반투명 오버레이.
/// 마우스로 드래그한 사각형을 0~1 정규화 영역(WatchRegion)으로 돌려준다.
/// Enter 저장, Esc 취소, 너무 작은 선택(오클릭)은 무시한다.
/// </summary>
public partial class RegionSelectWindow : Window
{
    /// <summary>이보다 작은 드래그는 오클릭으로 보고 무시한다(화면 픽셀).</summary>
    private const double MinDragPixels = 8;

    private readonly Rect _screenBounds;
    private readonly WatchRegion? _existing;
    private WatchRegion? _selection;
    private Point _dragStart;
    private bool _dragging;

    /// <summary>저장을 눌러 확정한 영역. 해제했거나 취소했으면 null.</summary>
    public WatchRegion? Region { get; private set; }

    /// <summary>기존 영역을 지우기로 확정했는지.</summary>
    public bool RegionRemoved { get; private set; }

    /// <param name="destinationName">안내 문구에 넣을 목적지 이름.</param>
    /// <param name="existing">이미 지정된 영역(점선 미리 보기). 없으면 null.</param>
    /// <param name="screenBounds">오버레이가 덮을 화면 영역(물리 픽셀, 액자 안 목적지 표시 영역).</param>
    public RegionSelectWindow(string destinationName, WatchRegion? existing, Rect screenBounds)
    {
        InitializeComponent();
        _screenBounds = screenBounds;
        _existing = existing?.Clone();

        if (_existing is { Mode: AlertMode.Changed })
            ChangedModeRadio.IsChecked = true;
        else
            SettledModeRadio.IsChecked = true;

        RemoveButton.IsEnabled = _existing is not null;
        SaveButton.IsEnabled = _existing is not null;
        if (!string.IsNullOrWhiteSpace(destinationName))
            InstructionText.Text = $"{destinationName} · {InstructionText.Text}";

        Loaded += (_, _) =>
        {
            Redraw();
            Activate();
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero)
                NativeMethods.SetForegroundWindow(handle);
        };
        SourceInitialized += (_, _) => ApplyPhysicalBounds();
    }

    /// <summary>WPF 논리 좌표 대신 Win32 물리 픽셀로 창을 액자 영역에 정확히 맞춘다.</summary>
    private void ApplyPhysicalBounds()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
            return;
        NativeMethods.SetWindowPos(handle, NativeMethods.HWND_TOPMOST,
            (int)Math.Round(_screenBounds.Left), (int)Math.Round(_screenBounds.Top),
            Math.Max(1, (int)Math.Round(_screenBounds.Width)),
            Math.Max(1, (int)Math.Round(_screenBounds.Height)),
            NativeMethods.SWP_SHOWWINDOW);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            TrySave();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => TrySave();

    private void TrySave()
    {
        WatchRegion? region = _selection ?? _existing?.Clone();
        if (region is null)
            return;
        region.Mode = CurrentMode();
        // 영역만 다시 그려도 기존 감도 설정은 유지한다(새 영역이면 기본값 Normal).
        region.Sensitivity = _existing?.Sensitivity ?? region.Sensitivity;
        Region = region;
        RegionRemoved = false;
        DialogResult = true;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        Region = null;
        RegionRemoved = true;
        DialogResult = true;
    }

    private AlertMode CurrentMode() =>
        ChangedModeRadio.IsChecked == true ? AlertMode.Changed : AlertMode.Settled;

    private void SelectCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left ||
            SelectCanvas.ActualWidth <= 0 || SelectCanvas.ActualHeight <= 0)
            return;
        _dragStart = ClampToCanvas(e.GetPosition(SelectCanvas));
        _dragging = true;
        SelectCanvas.CaptureMouse();
        SelectionRect.Visibility = Visibility.Collapsed;
        e.Handled = true;
    }

    private void SelectCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed)
            return;
        Point current = ClampToCanvas(e.GetPosition(SelectCanvas));
        PositionRect(SelectionRect, FromPoints(_dragStart, current));
        SelectionRect.Visibility = Visibility.Visible;
    }

    private void SelectCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
            return;
        _dragging = false;
        if (SelectCanvas.IsMouseCaptured)
            SelectCanvas.ReleaseMouseCapture();
        Point end = ClampToCanvas(e.GetPosition(SelectCanvas));
        Rect pixelRect = FromPoints(_dragStart, end);
        e.Handled = true;

        // 너무 작은 선택(오클릭)은 무시하고 이전 드래그 표시를 그대로 둔다.
        if (pixelRect.Width < MinDragPixels || pixelRect.Height < MinDragPixels)
        {
            Redraw();
            return;
        }

        WatchRegion? region = WatchRegion.FromPixelRect(pixelRect.Left, pixelRect.Top,
            pixelRect.Width, pixelRect.Height,
            SelectCanvas.ActualWidth, SelectCanvas.ActualHeight,
            enabled: true, CurrentMode());
        if (region is null)
        {
            Redraw();
            return;
        }

        _selection = region;
        Redraw();
        SaveButton.IsEnabled = true;
    }

    private void SelectCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    /// <summary>현재 선택(새 드래그 → 기존 영역 순)을 캔버스 픽셀 위치로 다시 그린다.</summary>
    private void Redraw()
    {
        double width = SelectCanvas.ActualWidth;
        double height = SelectCanvas.ActualHeight;
        if (width <= 0 || height <= 0)
            return;

        if (_selection is { } selection)
        {
            PositionRect(SelectionRect, new Rect(selection.X * width, selection.Y * height,
                selection.W * width, selection.H * height));
            SelectionRect.Visibility = Visibility.Visible;
            ExistingRegionRect.Visibility = Visibility.Collapsed;
        }
        else if (_existing is { } existing)
        {
            PositionRect(ExistingRegionRect, new Rect(existing.X * width, existing.Y * height,
                existing.W * width, existing.H * height));
            ExistingRegionRect.Visibility = Visibility.Visible;
            SelectionRect.Visibility = Visibility.Collapsed;
        }
        else
        {
            ExistingRegionRect.Visibility = Visibility.Collapsed;
            SelectionRect.Visibility = Visibility.Collapsed;
        }
    }

    private Point ClampToCanvas(Point point) => new(
        Math.Clamp(point.X, 0, SelectCanvas.ActualWidth),
        Math.Clamp(point.Y, 0, SelectCanvas.ActualHeight));

    private static Rect FromPoints(Point a, Point b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private static void PositionRect(Rectangle rect, Rect bounds)
    {
        Canvas.SetLeft(rect, bounds.Left);
        Canvas.SetTop(rect, bounds.Top);
        rect.Width = Math.Max(0, bounds.Width);
        rect.Height = Math.Max(0, bounds.Height);
    }
}
