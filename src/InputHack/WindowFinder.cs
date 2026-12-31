using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace InputHack;

/// <summary>열린 창 하나.</summary>
public sealed record OpenWindow(IntPtr Handle, string Title, string ExePath, uint ProcessId);

public static class WindowFinder
{
    /// <summary>제목이 있고 보이는 최상위 창 목록. 자기 창은 제외한다.</summary>
    public static List<OpenWindow> ListOpenWindows(IntPtr excludeHandle)
    {
        var result = new List<OpenWindow>();
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (hWnd == excludeHandle || !NativeMethods.IsWindowVisible(hWnd))
                return true;
            long exStyle = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
                return true;
            int length = NativeMethods.GetWindowTextLength(hWnd);
            if (length == 0)
                return true;
            var sb = new StringBuilder(length + 1);
            NativeMethods.GetWindowText(hWnd, sb, sb.Capacity);
            string title = sb.ToString();
            if (string.IsNullOrWhiteSpace(title))
                return true;
            NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
            string exePath = GetExePath(pid);
            if (exePath.Length == 0)
                return true;
            result.Add(new OpenWindow(hWnd, title, exePath, pid));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>실행 파일 경로가 같은 창을 찾는다. 제목이 등록 때와 같으면 우선한다.</summary>
    public static OpenWindow? FindByExe(string exePath, string preferredTitle, IntPtr excludeHandle)
    {
        var candidates = ListOpenWindows(excludeHandle)
            .Where(w => string.Equals(w.ExePath, exePath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (candidates.Count == 0)
            return null;
        return candidates.FirstOrDefault(
            w => string.Equals(w.Title, preferredTitle, StringComparison.OrdinalIgnoreCase))
            ?? candidates[0];
    }

    public static bool IsRunning(Destination destination, IntPtr excludeHandle) =>
        FindByExe(destination.ExePath, destination.WindowTitle, excludeHandle) is not null;

    /// <summary>창을 액자 좌표/크기(물리 픽셀)로 옮기고 앞으로 가져온다.</summary>
    public static bool MoveIntoFrame(IntPtr hWnd, Rect framePhysical)
    {
        if (!NativeMethods.IsWindow(hWnd))
            return false;
        if (NativeMethods.IsIconic(hWnd))
            NativeMethods.ShowWindow(hWnd, NativeMethods.SW_RESTORE);
        bool moved = NativeMethods.SetWindowPos(
            hWnd, IntPtr.Zero,
            (int)Math.Round(framePhysical.X), (int)Math.Round(framePhysical.Y),
            (int)Math.Round(framePhysical.Width), (int)Math.Round(framePhysical.Height),
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_SHOWWINDOW);
        NativeMethods.SetForegroundWindow(hWnd);
        return moved;
    }

    /// <summary>실행 파일 아이콘을 WPF 이미지로 가져온다. 실패하면 null.</summary>
    public static ImageSource? GetExeIcon(string exePath)
    {
        if (!File.Exists(exePath))
            return null;
        var info = new NativeMethods.SHFILEINFO();
        IntPtr ok = NativeMethods.SHGetFileInfo(
            exePath, 0, ref info,
            (uint)MarshalSizeOf(info),
            NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);
        if (ok == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            return null;
        try
        {
            ImageSource source = Imaging.CreateBitmapSourceFromHIcon(
                info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            NativeMethods.DestroyIcon(info.hIcon);
        }
    }

    private static int MarshalSizeOf(NativeMethods.SHFILEINFO info) =>
        System.Runtime.InteropServices.Marshal.SizeOf(info);

    private static string GetExePath(uint pid)
    {
        try
        {
            using Process process = Process.GetProcessById((int)pid);
            return process.MainModule?.FileName ?? "";
        }
        catch
        {
            // 관리자 권한 프로세스 등은 경로를 못 읽을 수 있다.
            return "";
        }
    }
}
