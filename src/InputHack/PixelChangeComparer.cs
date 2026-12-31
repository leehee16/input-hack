namespace InputHack;

/// <summary>
/// 이전 프레임과 현재 프레임(픽셀 바이트 버퍼)을 비교해 바뀐 픽셀 비율(0~1)을 계산하는 순수 헬퍼.
/// BGRA8·BGR24 같은 고정 채널 순서의 버퍼를 다루며 UI·캡처 타입에 의존하지 않는다.
/// </summary>
public static class PixelChangeComparer
{
    /// <summary>
    /// 두 프레임에서 바뀐 픽셀 비율(0~1)을 구한다.
    /// 한 픽셀의 어느 채널이든 <paramref name="channelTolerance"/>보다 크게 다르면 바뀐 픽셀로 센다.
    /// 크기·stride·버퍼 길이가 맞지 않으면 null을 반환한다(비교 불가 → 기준 프레임을 다시 잡아야 함).
    /// </summary>
    /// <param name="previous">이전 프레임 버퍼.</param>
    /// <param name="current">현재 프레임 버퍼.</param>
    /// <param name="width">영역 너비(픽셀).</param>
    /// <param name="height">영역 높이(픽셀).</param>
    /// <param name="stride">한 행의 바이트 수(패딩 포함). width * bytesPerPixel 이상이어야 한다.</param>
    /// <param name="bytesPerPixel">픽셀당 바이트 수(1~4, 예: BGRA8은 4, BGR24는 3).</param>
    /// <param name="channelTolerance">채널 차이가 이 값 이하면 무시한다(안티에일리어싱 노이즈 완화).</param>
    public static double? ChangedPixelRatio(
        ReadOnlySpan<byte> previous,
        ReadOnlySpan<byte> current,
        int width,
        int height,
        int stride,
        int bytesPerPixel = 4,
        int channelTolerance = 0)
    {
        if (!TryGetRequiredLength(width, height, stride, bytesPerPixel, out int required))
            return null;
        if (previous.Length < required || current.Length < required)
            return null;

        int changedPixels = 0;
        for (int y = 0; y < height; y++)
        {
            int row = y * stride;
            for (int x = 0; x < width; x++)
            {
                int offset = row + x * bytesPerPixel;
                for (int channel = 0; channel < bytesPerPixel; channel++)
                {
                    if (Math.Abs(previous[offset + channel] - current[offset + channel]) > channelTolerance)
                    {
                        changedPixels++;
                        break;
                    }
                }
            }
        }

        return (double)changedPixels / (width * height);
    }

    /// <summary>
    /// 두 버퍼의 바이트 차이 평균을 0~1로 정규화해 구한다(0이면 같음, 1이면 모든 바이트가 정반대).
    /// 길이가 다르거나 비어 있으면 null을 반환한다.
    /// </summary>
    public static double? MeanByteDifference(ReadOnlySpan<byte> previous, ReadOnlySpan<byte> current)
    {
        if (previous.Length != current.Length || previous.Length == 0)
            return null;

        long sum = 0;
        for (int i = 0; i < previous.Length; i++)
            sum += Math.Abs(previous[i] - current[i]);

        return sum / (previous.Length * 255.0);
    }

    internal static bool TryGetRequiredLength(int width, int height, int stride, int bytesPerPixel, out int required)
    {
        required = 0;
        if (width <= 0 || height <= 0 || bytesPerPixel <= 0 || bytesPerPixel > 4)
            return false;
        if (stride < width * bytesPerPixel)
            return false;

        long length = (long)stride * (height - 1) + (long)width * bytesPerPixel;
        if (length > int.MaxValue)
            return false;

        required = (int)length;
        return true;
    }
}

/// <summary>
/// 프레임을 받아 이전 프레임과의 변화율(0~1)을 내는 상태를 가진 추적기.
/// 첫 프레임이거나 크기·stride가 바뀌면 기준 프레임을 다시 잡고 0을 반환한다(리셋).
/// 스레드 안전하지 않으므로 한 스레드에서만 쓴다.
/// </summary>
public sealed class PixelChangeTracker
{
    private byte[]? _previous;
    private int _width;
    private int _height;
    private int _stride;
    private int _bytesPerPixel;

    /// <summary>채널 차이가 이 값 이하면 무시한다. 기본 0(정확 비교).</summary>
    public int ChannelTolerance { get; set; }

    /// <summary>비교할 이전 프레임이 있는지.</summary>
    public bool HasBaseline => _previous is not null;

    /// <summary>
    /// 현재 프레임을 받아 이전 프레임과 바뀐 픽셀 비율(0~1)을 반환하고, 기준 프레임을 현재 프레임으로 바꾼다.
    /// 첫 프레임이거나 크기·stride가 달라졌으면 기준 프레임만 새로 잡고 0을 반환한다.
    /// </summary>
    public double Update(ReadOnlySpan<byte> frame, int width, int height, int stride, int bytesPerPixel = 4)
    {
        if (!PixelChangeComparer.TryGetRequiredLength(width, height, stride, bytesPerPixel, out int required) ||
            frame.Length < required)
        {
            Reset();
            return 0;
        }

        bool sameShape = _previous is not null &&
            width == _width && height == _height && stride == _stride && bytesPerPixel == _bytesPerPixel;

        double ratio = 0;
        if (sameShape)
        {
            ratio = PixelChangeComparer.ChangedPixelRatio(
                _previous, frame, _width, _height, _stride, _bytesPerPixel, ChannelTolerance) ?? 0;
        }
        else
        {
            _previous = new byte[required];
        }

        frame.Slice(0, required).CopyTo(_previous);
        _width = width;
        _height = height;
        _stride = stride;
        _bytesPerPixel = bytesPerPixel;
        return ratio;
    }

    /// <summary>이전 프레임을 버려 다음 프레임을 새 기준으로 삼게 한다(ROI 변경·탭 전환 등).</summary>
    public void Reset()
    {
        _previous = null;
        _width = 0;
        _height = 0;
        _stride = 0;
        _bytesPerPixel = 0;
    }
}
