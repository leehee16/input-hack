using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace InputHack;

public partial class WindowPreviewPicker : Window
{
    private readonly OpenWindow _source;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private DwmThumbnail? _thumbnail;
    private Rect _imageBounds = Rect.Empty;
    private Point? _dragStart;
    private FramePlacement? _previousRegion;

    internal WindowPreviewPicker(OpenWindow source, FramePlacement? region)
    {
        _source = source;
        Region = region;
        InitializeComponent();
        SourceTitle.Text = source.Title;
        Loaded += (_, _) =>
        {
            RefreshThumbnail();
            _timer.Start();
        };
        _timer.Tick += (_, _) => RefreshThumbnail();
        Closed += (_, _) =>
        {
            _timer.Stop();
            SelectionOutline.IsOpen = false;
            _thumbnail?.Dispose();
        };
    }

    public FramePlacement? Region { get; private set; }

    private void RefreshThumbnail()
    {
        IntPtr ownHandle = new WindowInteropHelper(this).Handle;
        if (Surface.ActualWidth > 0 && Surface.ActualHeight > 0 && NativeMethods.IsWindowVisible(_source.Handle) &&
            !NativeMethods.IsIconic(_source.Handle) && WindowFinder.IsCurrentWindow(_source))
        {
            _thumbnail ??= DwmThumbnail.Register(ownHandle, _source.Handle);
            if (_thumbnail is not null && _thumbnail.TryGetSourceSize(out Size size))
            {
                Rect bounds = DwmThumbnail.Fit(size, new Rect(0, 0, Surface.ActualWidth, Surface.ActualHeight));
                if (_thumbnail.Show(DwmThumbnail.ClientRect(ownHandle, Surface, bounds)))
                {
                    if (bounds != _imageBounds && _dragStart is not null)
                        Surface.ReleaseMouseCapture();
                    _imageBounds = bounds;
                    UpdateSelection();
                    return;
                }
            }
        }

        Surface.ReleaseMouseCapture();
        _thumbnail?.Dispose();
        _thumbnail = null;
        _imageBounds = Rect.Empty;
        UpdateSelection();
    }

    private void Surface_MouseDown(object sender, MouseButtonEventArgs e)
    {
        Point point = e.GetPosition(Surface);
        if (!_imageBounds.Contains(point) || !Surface.CaptureMouse())
            return;
        _dragStart = point;
        _previousRegion = Region;
        Region = null;
        UpdateSelection();
        e.Handled = true;
    }

    private void Surface_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start)
            return;
        Point point = e.GetPosition(Surface);
        var corner = new Point(Math.Clamp(point.X, _imageBounds.Left, _imageBounds.Right),
            Math.Clamp(point.Y, _imageBounds.Top, _imageBounds.Bottom));
        var selection = new Rect(start, corner);
        Region = selection.Width >= 4 && selection.Height >= 4
            ? new FramePlacement((selection.Left - _imageBounds.Left) / _imageBounds.Width,
                (selection.Top - _imageBounds.Top) / _imageBounds.Height,
                selection.Width / _imageBounds.Width, selection.Height / _imageBounds.Height)
            : null;
        UpdateSelection();
    }

    private void Surface_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragStart is null)
            return;
        Surface_MouseMove(sender, e);
        _dragStart = null;
        Region ??= _previousRegion;
        Surface.ReleaseMouseCapture();
        UpdateSelection();
        e.Handled = true;
    }

    private void Surface_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragStart is null)
            return;
        _dragStart = null;
        Region = _previousRegion;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        bool available = !_imageBounds.IsEmpty;
        WholeButton.IsEnabled = available;
        SaveButton.IsEnabled = available && Region is not null && _dragStart is null;
        StatusText.Text = available ? "보고 싶은 부분을 드래그해 선택하세요." : "이 창의 실시간 미리보기를 불러올 수 없습니다.";
        if (available && Region is { } region)
        {
            SelectionOutline.HorizontalOffset = _imageBounds.Left + region.Left * _imageBounds.Width;
            SelectionOutline.VerticalOffset = _imageBounds.Top + region.Top * _imageBounds.Height;
            Outline.Width = region.Width * _imageBounds.Width;
            Outline.Height = region.Height * _imageBounds.Height;
            SelectionOutline.IsOpen = true;
        }
        else
        {
            SelectionOutline.IsOpen = false;
        }
    }

    private void Whole_Click(object sender, RoutedEventArgs e)
    {
        Region = new FramePlacement(0, 0, 1, 1);
        UpdateSelection();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (WindowFinder.IsCurrentWindow(_source) && Region is { IsValid: true })
            DialogResult = true;
    }
}
