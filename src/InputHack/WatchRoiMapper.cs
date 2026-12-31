namespace InputHack;

/// <summary>캡처 이미지 안에서 잘라낼 픽셀 사각형(왼쪽 위 원점).</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height);

/// <summary>
/// 0~1 정규화 알림 영역(<see cref="WatchRegion"/>)을 캡처 이미지의 픽셀 사각형으로 바꾸는 순수 계산.
/// 캡처 이미지 전체 크기와, 그 안에서 목적지 표시 영역이 차지하는 사각형(areaLeft/Top + areaWidth/Height)을 받는다.
/// 앱 창 캡처에는 보이지 않는 테두리 여백이 들어 있어 표시 영역이 이미지 안쪽에서 시작할 수 있다.
/// </summary>
public static class WatchRoiMapper
{
    public static bool TryMap(WatchRegion? region, int imageWidth, int imageHeight,
        int areaLeft, int areaTop, int areaWidth, int areaHeight, out PixelRect rect)
    {
        rect = default;
        if (region is null || !region.IsValid)
            return false;
        if (imageWidth <= 0 || imageHeight <= 0 || areaWidth <= 0 || areaHeight <= 0)
            return false;

        // 시작은 안쪽으로 floor, 끝은 바깥으로 ceil — 최소 1픽셀 크기를 보장한다.
        int x1 = areaLeft + (int)Math.Floor(region.X * areaWidth);
        int y1 = areaTop + (int)Math.Floor(region.Y * areaHeight);
        int x2 = areaLeft + (int)Math.Ceiling((region.X + region.W) * areaWidth);
        int y2 = areaTop + (int)Math.Ceiling((region.Y + region.H) * areaHeight);

        x1 = Math.Clamp(x1, 0, imageWidth);
        y1 = Math.Clamp(y1, 0, imageHeight);
        x2 = Math.Clamp(x2, 0, imageWidth);
        y2 = Math.Clamp(y2, 0, imageHeight);
        if (x2 <= x1 || y2 <= y1)
            return false;

        rect = new PixelRect(x1, y1, x2 - x1, y2 - y1);
        return true;
    }
}
