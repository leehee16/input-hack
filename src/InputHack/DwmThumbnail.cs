using System.Runtime.InteropServices;
using System.Windows;

namespace InputHack;

internal sealed class DwmThumbnail : IDisposable
{
    private const uint RectDestination = 0x01;
    private const uint RectSource = 0x02;
    private const uint Visible = 0x08;
    private IntPtr _handle;
    private (Int32Rect Destination, Int32Rect? Source)? _placement;

    private DwmThumbnail(IntPtr handle)
    {
        _handle = handle;
    }

    public static DwmThumbnail? Register(IntPtr destination, IntPtr source)
    {
        if (destination == IntPtr.Zero || source == IntPtr.Zero || destination == source)
            return null;
        return DwmRegisterThumbnail(destination, source, out IntPtr handle) >= 0 && handle != IntPtr.Zero
            ? new DwmThumbnail(handle) : null;
    }

    public bool TryGetSourceSize(out Size size)
    {
        if (_handle != IntPtr.Zero && DwmQueryThumbnailSourceSize(_handle, out NativeSize native) >= 0 &&
            native.Width > 0 && native.Height > 0)
        {
            size = new Size(native.Width, native.Height);
            return true;
        }
        size = Size.Empty;
        return false;
    }

    public bool Show(Int32Rect destination, Int32Rect? source = null)
    {
        if (_handle == IntPtr.Zero || destination.Width <= 0 || destination.Height <= 0)
            return false;
        if (_placement == (destination, source))
            return true;
        var properties = new ThumbnailProperties
        {
            Flags = RectDestination | Visible | (source is null ? 0 : RectSource),
            Destination = ToNative(destination),
            Source = source is { } crop ? ToNative(crop) : default,
            IsVisible = true,
        };
        if (DwmUpdateThumbnailProperties(_handle, in properties) < 0)
            return false;
        _placement = (destination, source);
        return true;
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero)
            return;
        DwmUnregisterThumbnail(_handle);
        _handle = IntPtr.Zero;
    }

    internal static Int32Rect ClientRect(IntPtr owner, FrameworkElement visual, Rect bounds)
    {
        Point topLeft = visual.PointToScreen(bounds.TopLeft);
        Point bottomRight = visual.PointToScreen(bounds.BottomRight);
        var left = new NativeMethods.POINT { X = (int)Math.Round(topLeft.X), Y = (int)Math.Round(topLeft.Y) };
        var right = new NativeMethods.POINT { X = (int)Math.Round(bottomRight.X), Y = (int)Math.Round(bottomRight.Y) };
        if (!ScreenToClient(owner, ref left) || !ScreenToClient(owner, ref right))
            return Int32Rect.Empty;
        return new Int32Rect(left.X, left.Y, Math.Max(0, right.X - left.X), Math.Max(0, right.Y - left.Y));
    }

    internal static Rect Fit(Size source, Rect bounds)
    {
        double scale = Math.Min(bounds.Width / source.Width, bounds.Height / source.Height);
        var size = new Size(source.Width * scale, source.Height * scale);
        return new Rect(bounds.Left + (bounds.Width - size.Width) / 2,
            bounds.Top + (bounds.Height - size.Height) / 2, size.Width, size.Height);
    }

    internal static Int32Rect Crop(Size size, FramePlacement region)
    {
        int left = Math.Clamp((int)Math.Floor(size.Width * region.Left), 0, (int)size.Width - 1);
        int top = Math.Clamp((int)Math.Floor(size.Height * region.Top), 0, (int)size.Height - 1);
        int right = Math.Clamp((int)Math.Ceiling(size.Width * (region.Left + region.Width)), left + 1, (int)size.Width);
        int bottom = Math.Clamp((int)Math.Ceiling(size.Height * (region.Top + region.Height)), top + 1, (int)size.Height);
        return new Int32Rect(left, top, right - left, bottom - top);
    }

    private static NativeMethods.RECT ToNative(Int32Rect rect) => new()
    {
        Left = rect.X,
        Top = rect.Y,
        Right = rect.X + rect.Width,
        Bottom = rect.Y + rect.Height,
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThumbnailProperties
    {
        public uint Flags;
        public NativeMethods.RECT Destination;
        public NativeMethods.RECT Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsVisible;
        [MarshalAs(UnmanagedType.Bool)]
        public bool SourceClientAreaOnly;
    }

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr window, ref NativeMethods.POINT point);

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out NativeSize size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, in ThumbnailProperties properties);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
}
