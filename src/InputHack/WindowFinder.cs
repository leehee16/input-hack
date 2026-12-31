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
        var paths = new Dictionary<uint, string>();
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
            if (!paths.TryGetValue(pid, out string? exePath))
            {
                exePath = GetExePath(pid);
                paths.Add(pid, exePath);
            }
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
    internal static OpenWindow? FindDestination(Destination destination, IReadOnlyList<OpenWindow> windows)
    {
        var candidates = windows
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

    internal static bool MoveIntoFrame(IntPtr handle, Rect frame, bool restore, bool allowSmaller = false)
    {
        if (restore && (NativeMethods.IsIconic(handle) || NativeMethods.IsZoomed(handle)))
            NativeMethods.ShowWindow(handle, NativeMethods.SW_RESTORE);

        var tile = new WindowFrameBounds.Rect(
            (int)Math.Round(frame.Left), (int)Math.Round(frame.Top),
            (int)Math.Round(frame.Right), (int)Math.Round(frame.Bottom));

        if (!NativeMethods.GetWindowRect(handle, out NativeMethods.RECT outer))
            return false;
        // GetWindowRect에는 보이지 않는 DWM 테두리(좌·우·하단 약 7~8px)가 포함된다.
        // 그 두께만큼 창 사각형을 바깥으로 넓혀 보이는 테두리가 타일 안쪽에 딱 맞게 한다.
        (NativeMethods.RECT visible, bool dwmSucceeded) = TryGetVisibleBounds(handle);
        WindowFrameBounds.Rect target = WindowFrameBounds.ExpandForInvisibleBorders(
            tile, ToFrameRect(outer), ToFrameRect(visible), dwmSucceeded);

        bool Matches(NativeMethods.RECT rect, bool allowSmallerBounds) =>
            Math.Abs(rect.Left - target.Left) <= 1 && Math.Abs(rect.Top - target.Top) <= 1 &&
            (allowSmallerBounds
                ? rect.Right > rect.Left && rect.Bottom > rect.Top && rect.Right <= target.Right + 1 && rect.Bottom <= target.Bottom + 1
                : Math.Abs(rect.Right - target.Right) <= 1 && Math.Abs(rect.Bottom - target.Bottom) <= 1);

        return Matches(outer, false) ||
            (NativeMethods.SetWindowPos(handle, IntPtr.Zero, target.Left, target.Top,
                target.Right - target.Left, target.Bottom - target.Top,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOZORDER) &&
             NativeMethods.GetWindowRect(handle, out outer) && Matches(outer, allowSmaller));
    }

    private static WindowFrameBounds.Rect ToFrameRect(NativeMethods.RECT rect) =>
        new(rect.Left, rect.Top, rect.Right, rect.Bottom);

    internal static bool SetTransitionsDisabled(IntPtr handle, bool disabled) =>
        SetDwmFlag(handle, NativeMethods.DWMWA_TRANSITIONS_FORCEDISABLED, disabled);

    internal static bool SetCloaked(IntPtr handle, bool cloaked) =>
        SetDwmFlag(handle, NativeMethods.DWMWA_CLOAK, cloaked);

    private static bool SetDwmFlag(IntPtr handle, int attribute, bool enabled) =>
        NativeMethods.DwmSetWindowAttribute(handle, attribute, enabled ? 1 : 0, sizeof(int)) == 0;

    private static (NativeMethods.RECT Bounds, bool Available) TryGetVisibleBounds(IntPtr handle)
    {
        int hr = NativeMethods.DwmGetWindowAttribute(handle, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
            out NativeMethods.RECT visible, System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RECT>());
        return (visible, hr == 0);
    }

    internal static bool IsTopmost(IntPtr handle) =>
        (NativeMethods.GetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE).ToInt64() &
         NativeMethods.WS_EX_TOPMOST) != 0;

    /// <summary>
    /// 창을 숨기지 않고 액자(frameHandle) 바로 뒤(z-order)로 내려 가린다.
    /// 액자와 같은 topmost 밴드에 끼워 넣어야 액자가 그 창을 덮는다(숨기지 않았으므로 계속 그려진다).
    /// </summary>
    internal static bool ParkBehind(IntPtr handle, IntPtr frameHandle, bool frameTopmost)
    {
        const uint flags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE;
        if (IsTopmost(handle) != frameTopmost &&
            !NativeMethods.SetWindowPos(handle,
                frameTopmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0, flags))
            return false;
        return NativeMethods.SetWindowPos(handle, frameHandle, 0, 0, 0, 0, flags);
    }

    /// <summary>handle이 reference보다 z-order에서 뒤(아래)에 있는지 위쪽 이웃을 거슬러 올라가 확인한다.</summary>
    internal static bool IsBehind(IntPtr handle, IntPtr reference)
    {
        if (handle == IntPtr.Zero || reference == IntPtr.Zero || handle == reference)
            return false;
        IntPtr current = NativeMethods.GetWindow(handle, NativeMethods.GW_HWNDPREV);
        for (int guard = 0; current != IntPtr.Zero && guard < 512; guard++)
        {
            if (current == reference)
                return true;
            current = NativeMethods.GetWindow(current, NativeMethods.GW_HWNDPREV);
        }
        return false;
    }

    /// <summary>
    /// 관리하기 전 z-order 이웃(originalPrev)이 아직 살아 있고 같은 topmost 밴드면 그 바로 뒤로 되돌린다.
    /// 이웃이 사라졌으면 건드리지 않는다(안전한 대체 = 현재 밴드 맨 위 유지).
    /// </summary>
    internal static bool RestoreZOrder(IntPtr handle, bool originalTopmost, IntPtr originalPrev)
    {
        if (originalPrev == IntPtr.Zero || originalPrev == handle ||
            !NativeMethods.IsWindow(originalPrev) || IsTopmost(originalPrev) != originalTopmost)
            return false;
        return NativeMethods.SetWindowPos(handle, originalPrev, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>
    /// SetWindowPos의 hWndInsertAfter가 액자를 자기 topmost 밴드의 맨 위로 올리려는 요청인지.
    /// HWND_TOP은 항상 밴드 맨 위로 올린다. HWND_TOPMOST는 액자가 이미 topmost일 때만 밴드 맨 위이고,
    /// topmost가 아니면 밴드 승격(topmost로 바꾸기)이므로 건드리면 안 된다.
    /// </summary>
    internal static bool IsTopOfBandRequest(IntPtr insertAfter, bool frameTopmost) =>
        insertAfter == IntPtr.Zero ||
        (insertAfter == NativeMethods.HWND_TOPMOST && frameTopmost);

    /// <summary>
    /// 액자(frameHandle)를 활성 앱 창(activeHandle) 바로 뒤(z-order)로 내린다
    /// (SetWindowPos(frameHandle, activeHandle, …, SWP_NOACTIVATE)).
    /// 활성 앱 창은 액자보다 앞에 남아 액자 영역의 빈 판을 덮고, 액자 바로 뒤에 끼워 둔
    /// 비활성 앱 창들은 여전히 액자 뒤에 남는다. 액자와 활성 앱 창이 같은 topmost 밴드이고
    /// 둘 다 보이며 최소화되지 않았을 때만 동작한다.
    /// </summary>
    internal static bool PlaceFrameBehindActive(IntPtr frameHandle, IntPtr activeHandle)
    {
        if (frameHandle == IntPtr.Zero || activeHandle == IntPtr.Zero || frameHandle == activeHandle ||
            !NativeMethods.IsWindow(frameHandle) || !NativeMethods.IsWindow(activeHandle) ||
            !NativeMethods.IsWindowVisible(frameHandle) || !NativeMethods.IsWindowVisible(activeHandle) ||
            NativeMethods.IsIconic(frameHandle) || NativeMethods.IsIconic(activeHandle) ||
            IsTopmost(frameHandle) != IsTopmost(activeHandle))
            return false;
        if (IsBehind(frameHandle, activeHandle))
            return true; // 이미 액자가 활성 앱 창보다 뒤에 있다.
        return NativeMethods.SetWindowPos(frameHandle, activeHandle, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>
    /// 활성 앱 창이 액자보다 앞에 보이도록 유지한다. 액자를 활성 앱 창 위로 올리는 대신
    /// 액자를 활성 앱 창 바로 뒤로 내려, Topmost 상태에서도 열린 우클릭 메뉴 팝업을 덮지 않는다.
    /// topmost 밴드가 다르면 먼저 액자와 같은 밴드로 맞춘다.
    /// </summary>
    internal static void KeepActiveAppInFront(IntPtr activeHandle, IntPtr frameHandle)
    {
        if (activeHandle == IntPtr.Zero || frameHandle == IntPtr.Zero || activeHandle == frameHandle ||
            !NativeMethods.IsWindow(activeHandle) || !NativeMethods.IsWindow(frameHandle))
            return;
        if (IsTopmost(activeHandle) != IsTopmost(frameHandle))
            SetStacking(activeHandle, IsTopmost(frameHandle), raise: false);
        PlaceFrameBehindActive(frameHandle, activeHandle);
    }

    internal static void SetStacking(IntPtr handle, bool topmost, bool raise)
    {
        const uint flags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE;
        if (IsTopmost(handle) != topmost)
            NativeMethods.SetWindowPos(handle, topmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
                0, 0, 0, 0, flags);
        if (raise)
            NativeMethods.SetWindowPos(handle, topmost ? NativeMethods.HWND_TOPMOST : IntPtr.Zero,
                0, 0, 0, 0, flags);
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
