using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace InputHack;

public partial class MainWindow
{
    private sealed record FrameResize(Destination Destination, FramePlacement Origin, Point Pointer,
        FramePlacement Current);

    private FrameResize? _frameResize;

    private bool CanResizeFrame(Destination? destination) =>
        destination is { IsEmpty: false } && FrameGrid.ActualWidth > 0 && FrameGrid.ActualHeight > 0 &&
        (destination.IsWeb ? _webViews.TryGetValue(destination, out var view) && GetWebCore(view) is not null
            : TryGetDisplayedActiveApp(out _));

    private void UpdateFrameResizeGrip()
    {
        bool visible = CanResizeFrame(_active);
        FrameResizeGrip.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
            return;

        // 외부 앱의 보이지 않는 Win32 테두리 바깥에 손잡이를 둔다.
        Rect bounds = GetFrameContentBounds(_active);
        Canvas.SetLeft(FrameResizeGrip, bounds.Right + 10);
        Canvas.SetTop(FrameResizeGrip, bounds.Bottom + 10);
    }

    private void FrameResize_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (_active is not { } destination || !CanResizeFrame(destination))
            return;

        FramePlacement placement = destination.GetFramePlacement();
        _frameResize = new FrameResize(destination, placement, Mouse.GetPosition(FrameGrid), placement);
    }

    private void FrameResize_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_frameResize is not { } resize || _active != resize.Destination || !CanResizeFrame(_active))
            return;

        Vector delta = Mouse.GetPosition(FrameGrid) - resize.Pointer;
        FramePlacement candidate = resize.Origin.Resize(resize.Origin.Width + delta.X / FrameGrid.ActualWidth,
            resize.Origin.Height + delta.Y / FrameGrid.ActualHeight);
        _frameResize = resize with { Current = ResizeDisplayedContent(candidate, resize.Current) };
        SyncFrameContent();
    }

    private void FrameResize_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        FrameResize? resize = _frameResize;
        _frameResize = null;
        if (resize is null)
            return;
        if (e.Canceled || _active != resize.Destination || resize.Origin == resize.Current || !CanResizeFrame(_active))
        {
            SyncFrameWindowPositions();
            return;
        }
        resize.Destination.FramePlacement = resize.Current;
        ApplyFramePlacement();
    }

    private void FrameResize_KeyDown(object sender, KeyEventArgs e)
    {
        const double step = 0.02;
        Vector delta = e.Key switch
        {
            Key.Left => new Vector(-step, 0),
            Key.Right => new Vector(step, 0),
            Key.Up => new Vector(0, -step),
            Key.Down => new Vector(0, step),
            _ => default,
        };
        if (delta.LengthSquared == 0 || FrameResizeGrip.IsDragging || _active is not { } destination ||
            !CanResizeFrame(destination))
            return;

        FramePlacement origin = destination.GetFramePlacement();
        FramePlacement resized = ResizeDisplayedContent(origin.Resize(origin.Width + delta.X, origin.Height + delta.Y), origin);
        if (resized != origin)
        {
            destination.FramePlacement = resized;
            ApplyFramePlacement();
        }
        e.Handled = true;
    }

    private FramePlacement ResizeDisplayedContent(FramePlacement candidate, FramePlacement previous)
    {
        if (_active is { IsWeb: true } || !TryGetDisplayedActiveApp(out IntPtr handle))
            return candidate;
        if (FitAppWindow(handle, FrameBoundsToScreen(GetPlacementBounds(candidate)), restore: false))
            return candidate;

        // 최소 크기를 강제하는 앱은 실제로 적용된 크기까지 되돌려 맞춘다.
        if (WindowFinder.TryGetVisibleWindowRect(handle, out Rect actual))
        {
            Vector size = FrameGrid.PointFromScreen(actual.BottomRight) - FrameGrid.PointFromScreen(actual.TopLeft);
            FramePlacement clamped = candidate.Resize(Math.Max(candidate.Width, size.X / FrameGrid.ActualWidth),
                Math.Max(candidate.Height, size.Y / FrameGrid.ActualHeight));
            if (clamped != candidate &&
                FitAppWindow(handle, FrameBoundsToScreen(GetPlacementBounds(clamped)), restore: false))
                return clamped;
        }
        FitAppWindow(handle, FrameBoundsToScreen(GetPlacementBounds(previous)), restore: false);
        return previous;
    }
}
