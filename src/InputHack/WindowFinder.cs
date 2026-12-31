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

    // 브라우저 이름처럼 제목 맨 뒤에 붙는 부분. 구분용 핵심 부분에서 제외한다.
    private static readonly string[] TitleSuffixes =
    {
        "Google Chrome", "Microsoft Edge", "Mozilla Firefox", "Brave", "Arc",
        "Opera", "Vivaldi", "Whale", "Chromium",
    };

    private static readonly string[] TitleSeparators = { " - ", " — ", " – ", " | ", " · " };

    /// <summary>
    /// 창 제목에서 구분에 쓸 핵심 부분(사이트/앱 이름 쪽)을 뽑는다.
    /// 예: "새 대화 - Muse - Google Chrome" → "Muse",
    ///     "ChatGPT - Google Chrome" → "ChatGPT",
    ///     "문서.docx - Word" → "Word", 구분자가 없으면 제목 전체.
    /// </summary>
    public static string ExtractTitleKey(string title)
    {
        string trimmed = title.Trim();
        if (trimmed.Length == 0)
            return "";
        string[] parts = trimmed.Split(TitleSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .ToArray();
        if (parts.Length <= 1)
            return trimmed;
        // 맨 뒤 브라우저 이름을 빼고, 남은 것 중 마지막(사이트/앱 이름 쪽)을 쓴다.
        if (TitleSuffixes.Contains(parts[^1], StringComparer.OrdinalIgnoreCase))
            parts = parts[..^1];
        return parts.Length == 0 ? trimmed : parts[^1];
    }

    /// <summary>
    /// 목적지 창을 찾는다. 실행 파일이 같고 제목이 등록 때와 정확히 같은 창을 우선하고,
    /// 없으면 제목에 핵심 부분(TitleKey)이 든 창을 찾는다.
    /// 제목이 안 맞는 같은 실행 파일 창은 임의로 가져오지 않는다.
    /// 제목 정보 없이 실행 파일만 등록한 경우에만 같은 실행 파일 첫 창을 쓴다.
    /// </summary>
    public static OpenWindow? FindDestination(Destination destination, IntPtr excludeHandle)
    {
        var candidates = ListOpenWindows(excludeHandle)
            .Where(w => string.Equals(w.ExePath, destination.ExePath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (candidates.Count == 0)
            return null;
        OpenWindow? exact = candidates.FirstOrDefault(
            w => string.Equals(w.Title, destination.WindowTitle, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact;
        string key = destination.TitleKey.Length > 0
            ? destination.TitleKey
            : ExtractTitleKey(destination.WindowTitle);
        if (key.Length == 0)
            return candidates[0];
        return candidates.FirstOrDefault(
            w => w.Title.Contains(key, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsRunning(Destination destination, IntPtr excludeHandle) =>
        FindDestination(destination, excludeHandle) is not null;

    /// <summary>
    /// 창을 액자 좌표/크기(물리 픽셀)로 옮기고 앞으로 가져온다.
    /// 최대화·최소화 상태면 먼저 풀고 크기를 강제한다.
    /// 실제로 액자 크기가 됐는지 확인해 돌려준다.
    /// </summary>
    public static bool MoveIntoFrame(IntPtr hWnd, Rect framePhysical, bool foreground = true)
    {
        if (!NativeMethods.IsWindow(hWnd))
            return false;
        if (NativeMethods.IsIconic(hWnd) || NativeMethods.IsZoomed(hWnd))
            NativeMethods.ShowWindow(hWnd, NativeMethods.SW_RESTORE);

        int x = (int)Math.Round(framePhysical.X);
        int y = (int)Math.Round(framePhysical.Y);
        int width = (int)Math.Round(framePhysical.Width);
        int height = (int)Math.Round(framePhysical.Height);

        for (int attempt = 0; attempt < 2; attempt++)
        {
            uint flags = NativeMethods.SWP_SHOWWINDOW |
                (foreground ? 0 : NativeMethods.SWP_NOACTIVATE);
            NativeMethods.SetWindowPos(
                hWnd, NativeMethods.HWND_TOPMOST, x, y, width, height, flags);
            if (FitsFrame(hWnd, x, y, width, height))
                break;
            // 크기를 거부하면 최대화가 다시 걸렸을 수 있어 풀고 한 번 더 강제한다.
            if (NativeMethods.IsZoomed(hWnd))
                NativeMethods.ShowWindow(hWnd, NativeMethods.SW_RESTORE);
        }
        if (foreground)
            NativeMethods.SetForegroundWindow(hWnd);
        return FitsFrame(hWnd, x, y, width, height);
    }

    /// <summary>창의 실제 위치/크기가 액자와 (몇 픽셀 오차 안에서) 같은지 본다.</summary>
    private static bool FitsFrame(IntPtr hWnd, int x, int y, int width, int height)
    {
        if (!NativeMethods.GetWindowRect(hWnd, out NativeMethods.RECT rect))
            return false;
        const int tolerance = 4;
        return Math.Abs(rect.Left - x) <= tolerance &&
               Math.Abs(rect.Top - y) <= tolerance &&
               Math.Abs(rect.Right - rect.Left - width) <= tolerance &&
               Math.Abs(rect.Bottom - rect.Top - height) <= tolerance;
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
