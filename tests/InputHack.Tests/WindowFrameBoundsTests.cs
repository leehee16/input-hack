using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class WindowFrameBoundsTests
{
    private static WindowFrameBounds.Rect R(int left, int top, int right, int bottom) =>
        new(left, top, right, bottom);

    [Fact]
    public void ExpandForInvisibleBorders_AppliesTypicalWindowsInvisibleFrame()
    {
        // 창 사각형(GetWindowRect)이 보이는 테두리보다 좌 7, 상 0, 우 7, 하 7px 바깥에 있는 보통 창.
        var tile = R(100, 50, 900, 650);
        var window = R(0, 0, 1000, 800);
        var visible = R(7, 0, 993, 793);

        WindowFrameBounds.Rect target =
            WindowFrameBounds.ExpandForInvisibleBorders(tile, window, visible, dwmSucceeded: true);

        Assert.Equal(R(93, 50, 907, 657), target);
    }

    [Fact]
    public void InvisibleBorderInsets_ReturnsEachSideThickness()
    {
        (int left, int top, int right, int bottom) = WindowFrameBounds.InvisibleBorderInsets(
            R(0, 0, 1000, 800), R(7, 0, 993, 793), dwmSucceeded: true);

        Assert.Equal((7, 0, 7, 7), (left, top, right, bottom));
    }

    [Fact]
    public void ExpandForInvisibleBorders_VisibleEqualsWindowRectKeepsTile()
    {
        var tile = R(100, 50, 900, 650);
        var window = R(10, 20, 910, 620);

        WindowFrameBounds.Rect target =
            WindowFrameBounds.ExpandForInvisibleBorders(tile, window, window, dwmSucceeded: true);

        Assert.Equal(tile, target);
    }

    [Theory]
    [InlineData(33)]
    [InlineData(64)]
    [InlineData(1000)]
    public void ExpandForInvisibleBorders_TooLargeInsetFallsBackToZeroOnlyForThatSide(int hugeLeftInset)
    {
        // 왼쪽 inset만 32px 초과로 비정상 — 왼쪽 보정은 0, 나머지 정상 면(우 7, 하 7)은 그대로 적용.
        var tile = R(100, 50, 900, 650);
        var window = R(0, 0, 2000, 800);
        var visible = R(hugeLeftInset, 0, 1993, 793);

        WindowFrameBounds.Rect target =
            WindowFrameBounds.ExpandForInvisibleBorders(tile, window, visible, dwmSucceeded: true);

        Assert.Equal(R(100, 50, 907, 657), target);
    }

    [Fact]
    public void ExpandForInvisibleBorders_MaxAllowedInsetIsStillApplied()
    {
        var tile = R(100, 50, 900, 650);
        var window = R(0, 0, 1000, 800);
        var visible = R(WindowFrameBounds.MaxInvisibleBorder, 0, 993, 793);

        WindowFrameBounds.Rect target =
            WindowFrameBounds.ExpandForInvisibleBorders(tile, window, visible, dwmSucceeded: true);

        Assert.Equal(R(100 - WindowFrameBounds.MaxInvisibleBorder, 50, 907, 657), target);
    }

    [Fact]
    public void ExpandForInvisibleBorders_NegativeInsetFallsBackToZero()
    {
        // 보이는 사각형이 창 사각형보다 바깥(음수 inset)이거나 상단이 뒤집힌 비정상 값 — 보정하지 않는다.
        var tile = R(100, 50, 900, 650);
        var window = R(0, 0, 1000, 800);
        var visible = R(-5, -3, 1000, 800);

        WindowFrameBounds.Rect target =
            WindowFrameBounds.ExpandForInvisibleBorders(tile, window, visible, dwmSucceeded: true);

        Assert.Equal(tile, target);
    }

    [Fact]
    public void ExpandForInvisibleBorders_DwmFailureKeepsOriginalTile()
    {
        var tile = R(100, 50, 900, 650);
        var window = R(0, 0, 1000, 800);
        var visible = R(7, 0, 993, 793);

        WindowFrameBounds.Rect target =
            WindowFrameBounds.ExpandForInvisibleBorders(tile, window, visible, dwmSucceeded: false);

        Assert.Equal(tile, target);
        Assert.Equal((0, 0, 0, 0), WindowFrameBounds.InvisibleBorderInsets(window, visible, dwmSucceeded: false));
    }

    [Fact]
    public void ExpandForInvisibleBorders_InvalidVisibleRectKeepsTile()
    {
        var tile = R(100, 50, 900, 650);
        var window = R(0, 0, 1000, 800);

        // 모두 0인 실패 기본값.
        Assert.Equal(tile,
            WindowFrameBounds.ExpandForInvisibleBorders(tile, window, R(0, 0, 0, 0), dwmSucceeded: true));
        // 뒤집힌 사각형.
        Assert.Equal(tile,
            WindowFrameBounds.ExpandForInvisibleBorders(tile, window, R(500, 400, 100, 100), dwmSucceeded: true));
    }

    [Fact]
    public void InvisibleBorderInsets_SanitizesEachSideIndependently()
    {
        // 좌: -5(음수) → 0, 상: 0 → 0, 우: 40(32 초과) → 0, 하: 8 → 8.
        var window = R(0, 0, 1000, 800);
        var visible = R(-5, 0, 960, 792);

        (int left, int top, int right, int bottom) =
            WindowFrameBounds.InvisibleBorderInsets(window, visible, dwmSucceeded: true);

        Assert.Equal((0, 0, 0, 8), (left, top, right, bottom));
    }
}
