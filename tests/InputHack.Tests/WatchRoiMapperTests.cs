using InputHack;
using Xunit;

namespace InputHack.Tests;

public class WatchRoiMapperTests
{
    private static WatchRegion Region(double x, double y, double w, double h) =>
        new() { X = x, Y = y, W = w, H = h, Enabled = true, Mode = AlertMode.Settled };

    [Fact]
    public void TryMap_MapsNormalizedRegionToPixels()
    {
        bool ok = WatchRoiMapper.TryMap(Region(0.25, 0.5, 0.5, 0.25), 1000, 800,
            0, 0, 1000, 800, out PixelRect rect);

        Assert.True(ok);
        Assert.Equal(new PixelRect(250, 400, 500, 200), rect);
    }

    [Fact]
    public void TryMap_RoundsStartDownAndEndUp()
    {
        // 0.333*100 = 33.3 → 시작 33, 끝 0.666*100 = 66.6 → 67 (최소 1픽셀 보장)
        bool ok = WatchRoiMapper.TryMap(Region(0.333, 0.333, 0.333, 0.333), 100, 100,
            0, 0, 100, 100, out PixelRect rect);

        Assert.True(ok);
        Assert.Equal(new PixelRect(33, 33, 34, 34), rect);
    }

    [Fact]
    public void TryMap_AddsAreaOffsetForInvisibleWindowBorder()
    {
        // 앱 창 캡처(1200x900) 안에서 표시 영역이 (8, 0)에서 시작해 1184x860
        bool ok = WatchRoiMapper.TryMap(Region(0.5, 0.25, 0.25, 0.5), 1200, 900,
            8, 0, 1184, 860, out PixelRect rect);

        Assert.True(ok);
        Assert.Equal(new PixelRect(8 + 592, 215, 296, 430), rect);
    }

    [Fact]
    public void TryMap_ClampsToImageBounds()
    {
        // 표시 영역이 이미지 경계를 넘어도 이미지 안으로 잘라 낸다.
        // 시작 30+50=80, 끝 min(30+100, 100)=100 → 폭 20
        bool ok = WatchRoiMapper.TryMap(Region(0.5, 0.5, 0.5, 0.5), 100, 100,
            30, 30, 100, 100, out PixelRect rect);

        Assert.True(ok);
        Assert.Equal(new PixelRect(80, 80, 20, 20), rect);
    }

    [Fact]
    public void TryMap_ReturnsFalseWhenRegionFallsOutsideImage()
    {
        // 표시 영역이 이미지 밖(왼쪽 100픽셀 여백)에서 시작하면 ROI가 전부 경계 밖 → 매핑 불가.
        Assert.False(WatchRoiMapper.TryMap(Region(0.1, 0.1, 0.2, 0.2), 100, 100,
            100, 100, 50, 50, out _));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-10, 100)]
    [InlineData(100, -5)]
    public void TryMap_RejectsNonPositiveImageSize(int imageWidth, int imageHeight)
    {
        Assert.False(WatchRoiMapper.TryMap(Region(0.1, 0.1, 0.2, 0.2), imageWidth, imageHeight,
            0, 0, 100, 100, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void TryMap_RejectsNonPositiveArea(int areaSize)
    {
        Assert.False(WatchRoiMapper.TryMap(Region(0.1, 0.1, 0.2, 0.2), 100, 100,
            0, 0, areaSize, 100, out _));
    }

    [Fact]
    public void TryMap_RejectsInvalidOrMissingRegion()
    {
        Assert.False(WatchRoiMapper.TryMap(null, 100, 100, 0, 0, 100, 100, out _));
        Assert.False(WatchRoiMapper.TryMap(Region(0.95, 0.95, 0.2, 0.2), 100, 100, 0, 0, 100, 100, out _));
        Assert.False(WatchRoiMapper.TryMap(Region(0.1, 0.1, 0.001, 0.2), 100, 100, 0, 0, 100, 100, out _));
    }
}
