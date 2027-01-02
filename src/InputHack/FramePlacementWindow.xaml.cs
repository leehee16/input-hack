using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace InputHack;

public partial class FramePlacementWindow : Window
{
    private Point _dragStart;
    private FramePlacement _dragPlacement = new(0, 0, 1, 1);

    public FramePlacementWindow(Destination destination, double frameWidth, double frameHeight)
    {
        InitializeComponent();
        double aspect = frameWidth > 0 && frameHeight > 0 ? frameWidth / frameHeight : 1;
        aspect = Math.Clamp(aspect, 0.5, 2.5);
        Preview.Width = Math.Min(510, 300 * aspect);
        Preview.Height = Preview.Width / aspect;
        TabLabel.Text = destination.DisplayName;
        Placement = destination.GetFramePlacement();
        RenderPlacement();
    }

    public FramePlacement Placement { get; private set; }

    private void RenderPlacement()
    {
        double left = Placement.Left * Preview.Width;
        double top = Placement.Top * Preview.Height;
        MoveHandle.Width = Placement.Width * Preview.Width;
        MoveHandle.Height = Placement.Height * Preview.Height;
        SetPosition(MoveHandle, left, top);
        ResizeHandle.Width = Math.Min(16, MoveHandle.Width);
        ResizeHandle.Height = Math.Min(16, MoveHandle.Height);
        SetPosition(ResizeHandle, left + MoveHandle.Width - ResizeHandle.Width,
            top + MoveHandle.Height - ResizeHandle.Height);
    }

    private static void SetPosition(FrameworkElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
    }

    private void Placement_DragStarted(object sender, DragStartedEventArgs e)
    {
        _dragStart = Mouse.GetPosition(Preview);
        _dragPlacement = Placement;
    }

    private void Placement_DragDelta(object sender, DragDeltaEventArgs e)
    {
        Vector delta = Mouse.GetPosition(Preview) - _dragStart;
        AdjustPlacement(_dragPlacement, delta.X / Preview.Width, delta.Y / Preview.Height,
            resize: sender == ResizeHandle);
    }

    private void Placement_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (e.Canceled)
        {
            Placement = _dragPlacement;
            RenderPlacement();
        }
    }

    private void Placement_KeyDown(object sender, KeyEventArgs e)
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
        if (delta.LengthSquared == 0)
            return;

        AdjustPlacement(Placement, delta.X, delta.Y, resize: sender == ResizeHandle);
        e.Handled = true;
    }

    private void AdjustPlacement(FramePlacement origin, double x, double y, bool resize)
    {
        if (resize)
        {
            double maxWidth = 1 - origin.Left;
            double maxHeight = 1 - origin.Top;
            double minWidth = Math.Min(0.12, origin.Width);
            double minHeight = Math.Min(0.12, origin.Height);
            Placement = origin with
            {
                Width = Math.Clamp(origin.Width + x, Math.Min(minWidth, maxWidth), maxWidth),
                Height = Math.Clamp(origin.Height + y, Math.Min(minHeight, maxHeight), maxHeight),
            };
        }
        else
        {
            Placement = origin with
            {
                Left = Math.Clamp(origin.Left + x, 0, Math.Max(0, 1 - origin.Width)),
                Top = Math.Clamp(origin.Top + y, 0, Math.Max(0, 1 - origin.Height)),
            };
        }
        RenderPlacement();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        Placement = new FramePlacement(0, 0, 1, 1);
        RenderPlacement();
    }

    private void Save_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
