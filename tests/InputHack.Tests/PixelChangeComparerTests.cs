using InputHack;
using Xunit;

namespace InputHack.Tests;

public class PixelChangeComparerTests
{
    // 2x2 BGRA8 프레임(모든 픽셀 같은 값)을 만든다.
    private static byte[] Frame(byte b, byte g, byte r, byte a = 255)
        => new byte[] { b, g, r, a, b, g, r, a, b, g, r, a, b, g, r, a };

    [Fact]
    public void IdenticalFrames_ReturnZero()
    {
        byte[] a = Frame(10, 20, 30);
        byte[] b = Frame(10, 20, 30);

        Assert.Equal(0d, PixelChangeComparer.ChangedPixelRatio(a, b, 2, 2, 8)!.Value);
    }

    [Fact]
    public void OneChangedPixelOutOfFour_ReturnsQuarter()
    {
        byte[] previous = Frame(0, 0, 0);
        byte[] current = Frame(0, 0, 0);
        current[8] = 200; // 세 번째 픽셀의 B 채널만 변경

        Assert.Equal(0.25, PixelChangeComparer.ChangedPixelRatio(previous, current, 2, 2, 8)!.Value);
    }

    [Fact]
    public void ChannelTolerance_IgnoresSmallNoise()
    {
        byte[] previous = Frame(100, 100, 100);
        byte[] current = Frame(105, 100, 100); // B 채널이 5만큼 다름

        Assert.Equal(0d, PixelChangeComparer.ChangedPixelRatio(previous, current, 2, 2, 8, 4, channelTolerance: 5)!.Value);
        Assert.Equal(1d, PixelChangeComparer.ChangedPixelRatio(previous, current, 2, 2, 8, 4, channelTolerance: 4)!.Value);
    }

    [Fact]
    public void StridePadding_IsIgnored()
    {
        // 2x2, 픽셀당 4바이트, stride 12(행 끝에 4바이트 패딩). 패딩만 다르면 변화 없음.
        byte[] previous = new byte[24];
        byte[] current = new byte[24];
        current[8] = 255;  // 첫 행의 패딩
        current[20] = 255; // 둘째 행의 패딩

        Assert.Equal(0d, PixelChangeComparer.ChangedPixelRatio(previous, current, 2, 2, 12)!.Value);

        current[0] = 255; // 실제 픽셀 변경
        Assert.Equal(0.25, PixelChangeComparer.ChangedPixelRatio(previous, current, 2, 2, 12)!.Value);
    }

    [Fact]
    public void MismatchedBuffersOrSize_ReturnNull()
    {
        byte[] previous = Frame(0, 0, 0);
        byte[] current = Frame(0, 0, 0);

        Assert.Null(PixelChangeComparer.ChangedPixelRatio(previous, current, 3, 2, 12)); // 버퍼가 모자람
        Assert.Null(PixelChangeComparer.ChangedPixelRatio(previous, current, 2, 2, 4));  // stride가 너무 작음
        Assert.Null(PixelChangeComparer.ChangedPixelRatio(previous, current, 0, 2, 8));
    }

    [Fact]
    public void MeanByteDifference_IsNormalized()
    {
        byte[] previous = new byte[] { 0, 0, 0, 0 };
        byte[] current = new byte[] { 255, 0, 0, 0 };

        Assert.Equal(0d, PixelChangeComparer.MeanByteDifference(previous, previous)!.Value);
        Assert.Equal(0.25, PixelChangeComparer.MeanByteDifference(previous, current)!.Value);
        Assert.Null(PixelChangeComparer.MeanByteDifference(previous, new byte[3]));
        Assert.Null(PixelChangeComparer.MeanByteDifference(ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void Tracker_FirstFrameIsBaselineAndThenCompares()
    {
        var tracker = new PixelChangeTracker();
        byte[] frame = Frame(10, 10, 10);

        Assert.Equal(0d, tracker.Update(frame, 2, 2, 8)); // 첫 프레임 → 기준
        Assert.True(tracker.HasBaseline);

        Assert.Equal(0d, tracker.Update(Frame(10, 10, 10), 2, 2, 8)); // 같은 프레임

        byte[] changed = Frame(10, 10, 10);
        changed[4] = 99; // 두 번째 픽셀
        Assert.Equal(0.25, tracker.Update(changed, 2, 2, 8));
    }

    [Fact]
    public void Tracker_ResetsWhenSizeChanges()
    {
        var tracker = new PixelChangeTracker();
        tracker.Update(Frame(0, 0, 0), 2, 2, 8);

        // 크기가 바뀌면 이전 프레임을 버리고 새 기준으로 잡는다(변화율 0).
        byte[] larger = new byte[3 * 3 * 4];
        Assert.Equal(0d, tracker.Update(larger, 3, 3, 12));
        Assert.True(tracker.HasBaseline);

        byte[] largerChanged = new byte[3 * 3 * 4];
        largerChanged[0] = 255; // 9픽셀 중 1픽셀
        Assert.Equal(1.0 / 9.0, tracker.Update(largerChanged, 3, 3, 12), 6);

        // 작은 버퍼가 들어오면 버리고 0을 반환한다.
        Assert.Equal(0d, tracker.Update(new byte[4], 2, 2, 8));
        Assert.False(tracker.HasBaseline);
    }

    [Fact]
    public void Tracker_ResetAndToleranceWork()
    {
        var tracker = new PixelChangeTracker { ChannelTolerance = 5 };
        byte[] frame = Frame(100, 100, 100);
        tracker.Update(frame, 2, 2, 8);

        Assert.Equal(0d, tracker.Update(Frame(104, 100, 100), 2, 2, 8)); // 허용 오차 이내
        Assert.Equal(1d, tracker.Update(Frame(110, 100, 100), 2, 2, 8)); // 기준(104)과 6 차이 → 변경

        tracker.Reset();
        Assert.False(tracker.HasBaseline);
        Assert.Equal(0d, tracker.Update(Frame(200, 200, 200), 2, 2, 8)); // 새 기준
    }
}
