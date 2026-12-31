using System.Buffers;
using System.Runtime.InteropServices;

namespace InputHack;

/// <summary>
/// 액자 뒤(z-order)에 가려 둔 앱 창의 화면을 읽어 ROI 픽셀(BGRA8)만 뽑는다.
/// Windows.Graphics.Capture(Direct3D11 프레임 풀) 대신 PrintWindow(PW_RENDERFULLCONTENT) + GDI를 쓴다.
/// - 외부 패키지·WinRT/D3D interop 없이 Win32 P/Invoke만으로 컴파일된다(TFM 변경 불필요).
/// - 가려진 창도 자기 창을 직접 그려 HDC로 내보내므로 액자 뒤에 있어도 내용이 살아 있다.
/// - 최소화·숨김 창은 그릴 수 없으므로 null(건너뜀). 호출부가 상태를 확인한다.
/// 무거운 작업이므로 UI 스레드가 아닌 백그라운드에서 호출한다.
/// </summary>
internal static class WindowFrameCapturer
{
    private const uint PW_RENDERFULLCONTENT = 0x00000002;
    private const uint DIB_RGB_COLORS = 0;
    private const int BI_RGB = 0;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines,
        [Out] byte[] lpvBits, ref BITMAPINFO lpbmi, uint usage);

    /// <summary>
    /// 앱 창(handle)을 캡처해 정규화 ROI에 해당하는 픽셀만 BGRA8(위→아래, stride = Width*4)로 돌려준다.
    /// 창이 없거나 최소화·숨김이거나 캡처에 실패하면 null.
    /// </summary>
    public static byte[]? CaptureRoi(IntPtr handle, WatchRegion region, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (handle == IntPtr.Zero || !IsWindow(handle) || !IsWindowVisible(handle) || IsIconic(handle))
            return null;
        if (!GetWindowRect(handle, out RECT outer))
            return null;

        int boundsWidth = outer.Right - outer.Left;
        int boundsHeight = outer.Bottom - outer.Top;
        if (boundsWidth <= 1 || boundsHeight <= 1 || (long)boundsWidth * boundsHeight > 64L * 1024 * 1024)
            return null;

        // PrintWindow 그림에는 보이지 않는 테두리(그림자 여백)까지 들어 있다. ROI 기준이 되는 표시 영역은
        // DWM 확장 프레임 경계이므로 그 안쪽 여백을 더해 픽셀 위치를 잡는다.
        RECT visible = outer;
        if (DwmGetWindowAttribute(handle, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT dwm,
                Marshal.SizeOf<RECT>()) == 0 &&
            dwm.Right > dwm.Left && dwm.Bottom > dwm.Top)
            visible = dwm;

        int areaLeft = Math.Clamp(visible.Left - outer.Left, 0, boundsWidth);
        int areaTop = Math.Clamp(visible.Top - outer.Top, 0, boundsHeight);
        int areaWidth = Math.Clamp(visible.Right - visible.Left, 0, boundsWidth - areaLeft);
        int areaHeight = Math.Clamp(visible.Bottom - visible.Top, 0, boundsHeight - areaTop);
        if (!WatchRoiMapper.TryMap(region, boundsWidth, boundsHeight, areaLeft, areaTop,
                areaWidth, areaHeight, out PixelRect roi))
            return null;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return null;
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr bitmap = memDc != IntPtr.Zero
            ? CreateCompatibleBitmap(screenDc, boundsWidth, boundsHeight)
            : IntPtr.Zero;
        try
        {
            if (memDc == IntPtr.Zero || bitmap == IntPtr.Zero)
                return null;

            IntPtr previous = SelectObject(memDc, bitmap);
            bool printed;
            try
            {
                printed = PrintWindow(handle, memDc, PW_RENDERFULLCONTENT);
                if (!printed)
                    printed = PrintWindow(handle, memDc, 0);
            }
            finally
            {
                SelectObject(memDc, previous);
            }
            if (!printed)
                return null;

            // 위→아래 순서(biHeight 음수) 32비트 DIB로 받는다. 알파 채널은 0으로 채워지고
            // 비교기(PixelChangeComparer)는 양쪽 프레임을 같은 방식으로 비교하므로 상관없다.
            var info = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = boundsWidth,
                    biHeight = -boundsHeight,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB,
                },
            };
            byte[] full = ArrayPool<byte>.Shared.Rent(boundsWidth * boundsHeight * 4);
            try
            {
                if (GetDIBits(memDc, bitmap, 0, (uint)boundsHeight, full, ref info, DIB_RGB_COLORS) == 0)
                    return null;

                int stride = roi.Width * 4;
                byte[] result = new byte[stride * roi.Height];
                for (int row = 0; row < roi.Height; row++)
                {
                    int sourceOffset = ((roi.Y + row) * boundsWidth + roi.X) * 4;
                    Buffer.BlockCopy(full, sourceOffset, result, row * stride, stride);
                }
                width = roi.Width;
                height = roi.Height;
                return result;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(full);
            }
        }
        finally
        {
            if (bitmap != IntPtr.Zero)
                DeleteObject(bitmap);
            if (memDc != IntPtr.Zero)
                DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
