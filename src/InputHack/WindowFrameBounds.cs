namespace InputHack;

/// <summary>
/// 외부 앱 창의 보이지 않는 DWM 테두리(리사이즈 프레임)를 보정하는 순수 계산.
/// Windows 10/11의 <c>GetWindowRect</c> 사각형은 실제로 보이는 창(<c>DWMWA_EXTENDED_FRAME_BOUNDS</c>)
/// 바깥에 좌·우·하단 약 7~8px의 보이지 않는 테두리를 더 포함한다. 타일 영역에 창을 그대로 맞추면
/// 보이는 창이 그만큼 안쪽으로 줄어들어 여백이 생기므로, 타일 사각형을 그 두께만큼 바깥으로 넓혀
/// 창 사각형(GetWindowRect 기준)을 배치한다.
/// WPF·Win32에 의존하지 않아 단위 테스트로 검증한다.
/// </summary>
public static class WindowFrameBounds
{
    /// <summary>보정으로 인정하는 최대 보이지 않는 테두리 두께(px). 이보다 크거나 음수인 면은 비정상으로 보고 보정하지 않는다.</summary>
    public const int MaxInvisibleBorder = 32;

    /// <summary>화면 픽셀 기준 창 사각형.</summary>
    public readonly record struct Rect(int Left, int Top, int Right, int Bottom);

    /// <summary>
    /// 창 사각형(<paramref name="windowRect"/>, GetWindowRect)과 보이는 테두리(<paramref name="visibleFrame"/>,
    /// DWMWA_EXTENDED_FRAME_BOUNDS)의 차이로 보이지 않는 테두리 두께를 좌·상·우·하 inset으로 계산한다.
    /// <paramref name="dwmSucceeded"/>가 false이거나 보이는 사각형이 비정상(비어 있거나 뒤집힘)이면 모두 0이다.
    /// 각 inset이 음수이거나 <see cref="MaxInvisibleBorder"/>px 초과이면 그 면만 0으로 폴백한다.
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom) InvisibleBorderInsets(
        Rect windowRect, Rect visibleFrame, bool dwmSucceeded)
    {
        if (!dwmSucceeded ||
            visibleFrame.Right <= visibleFrame.Left || visibleFrame.Bottom <= visibleFrame.Top)
            return default;

        int left = Sanitize(visibleFrame.Left - windowRect.Left);
        int top = Sanitize(visibleFrame.Top - windowRect.Top);
        int right = Sanitize(windowRect.Right - visibleFrame.Right);
        int bottom = Sanitize(windowRect.Bottom - visibleFrame.Bottom);
        return (left, top, right, bottom);
    }

    /// <summary>
    /// 목표 액자 사각형(<paramref name="frameBounds"/>)에 보이는 창이 딱 맞도록, 보이지 않는 테두리만큼
    /// 바깥으로 넓힌 창 사각형(GetWindowRect 기준)을 돌려준다.
    /// targetLeft = tileLeft - leftInset, targetTop = tileTop - topInset,
    /// targetRight = tileRight + rightInset, targetBottom = tileBottom + bottomInset.
    /// DWM 조회 실패 등으로 보정할 수 없으면 원본 타일 사각형을 그대로 돌려준다.
    /// </summary>
    public static Rect ExpandForInvisibleBorders(
        Rect frameBounds, Rect windowRect, Rect visibleFrame, bool dwmSucceeded)
    {
        if (!dwmSucceeded)
            return frameBounds;

        (int left, int top, int right, int bottom) =
            InvisibleBorderInsets(windowRect, visibleFrame, dwmSucceeded);
        return new Rect(
            frameBounds.Left - left,
            frameBounds.Top - top,
            frameBounds.Right + right,
            frameBounds.Bottom + bottom);
    }

    private static int Sanitize(int inset) =>
        inset is < 0 or > MaxInvisibleBorder ? 0 : inset;
}
