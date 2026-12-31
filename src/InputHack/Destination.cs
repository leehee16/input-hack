using System.Text.Json.Serialization;

namespace InputHack;

/// <summary>
/// 목적지 안에서 알림을 감시할 영역(ROI).
/// 액자(칸 안 표시 크기 포함) 영역 기준 정규화 좌표(0~1, 좌상단 원점)라서
/// 창 크기·DPI·칸 배치가 바뀌어도 같은 화면 부위를 가리킨다.
/// </summary>
public sealed class WatchRegion
{
    /// <summary>이보다 작은 폭·높이는 영역으로 보지 않는다(0~1 정규화 기준, 1%).</summary>
    public const double MinSize = 0.01;

    /// <summary>왼쪽(0~1).</summary>
    public double X { get; set; }

    /// <summary>위쪽(0~1).</summary>
    public double Y { get; set; }

    /// <summary>너비(0~1).</summary>
    public double W { get; set; }

    /// <summary>높이(0~1).</summary>
    public double H { get; set; }

    /// <summary>이 목적지의 알림 감시 켜짐/꺼짐.</summary>
    public bool Enabled { get; set; }

    /// <summary>알림 방식. 기본은 Settled(움직임이 멈추면 알림), Changed는 반전 옵션(바뀌면 알림).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AlertMode Mode { get; set; } = AlertMode.Settled;

    /// <summary>좌표가 0~1 범위 안이고 최소 크기 이상인지.</summary>
    [JsonIgnore]
    public bool IsValid => IsValidBounds(X, Y, W, H);

    /// <summary>정규화 좌표 네 값이 유효한지 검사한다.</summary>
    public static bool IsValidBounds(double x, double y, double w, double h) =>
        double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(w) && double.IsFinite(h) &&
        x >= 0 && y >= 0 && w >= MinSize && h >= MinSize &&
        x + w <= 1 + 1e-6 && y + h <= 1 + 1e-6;

    /// <summary>
    /// 드래그한 픽셀 영역을 0~1 정규화 영역으로 바꾼다.
    /// 영역 밖으로 넘친 부분은 잘라 내고, 최소 크기보다 작거나 영역 크기가 0이면 null.
    /// </summary>
    public static WatchRegion? FromPixelRect(double left, double top, double width, double height,
        double areaWidth, double areaHeight, bool enabled, AlertMode mode)
    {
        if (!double.IsFinite(left) || !double.IsFinite(top) ||
            !double.IsFinite(width) || !double.IsFinite(height) ||
            !double.IsFinite(areaWidth) || !double.IsFinite(areaHeight) ||
            !(areaWidth > 0) || !(areaHeight > 0))
            return null;
        double x1 = Math.Clamp(left / areaWidth, 0, 1);
        double y1 = Math.Clamp(top / areaHeight, 0, 1);
        double x2 = Math.Clamp((left + width) / areaWidth, 0, 1);
        double y2 = Math.Clamp((top + height) / areaHeight, 0, 1);
        double w = x2 - x1;
        double h = y2 - y1;
        if (!(w >= MinSize) || !(h >= MinSize))
            return null;
        return new WatchRegion { X = x1, Y = y1, W = w, H = h, Enabled = enabled, Mode = mode };
    }

    /// <summary>
    /// 저장 파일에서 읽은 영역을 정리한다. 유효하지 않으면 null(영역 없음)로 지우고,
    /// 모르는 알림 방식은 기본값(Settled)으로 되돌린다.
    /// </summary>
    public static WatchRegion? Normalize(WatchRegion? region)
    {
        if (region is null || !region.IsValid)
            return null;
        if (!Enum.IsDefined(region.Mode))
            region.Mode = AlertMode.Settled;
        return region;
    }

    /// <summary>같은 값을 가진 복사본.</summary>
    public WatchRegion Clone() => new()
    {
        X = X, Y = Y, W = W, H = H, Enabled = Enabled, Mode = Mode,
    };
}

/// <summary>등록된 목적지 하나. 아이콘 줄의 항목이다.</summary>
public sealed class Destination
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? CustomName { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(CustomName) ? Name : CustomName;
    /// <summary>목적지 종류: "app", "web", "layout".</summary>
    public string Kind { get; set; } = "app";
    /// <summary>웹 목적지 주소. Kind가 "web"일 때 쓴다.</summary>
    public string Url { get; set; } = "";
    /// <summary>등록할 때 본 창 제목. 창을 다시 찾을 때 정확 일치를 우선한다.</summary>
    public string WindowTitle { get; set; } = "";
    /// <summary>
    /// 제목에서 뽑은 구분용 핵심 부분(사이트/앱 이름 쪽).
    /// 같은 실행 파일 창이 여럿일 때 제목에 이 부분이 든 창을 찾는다.
    /// 비어 있으면 WindowTitle에서 뽑아 쓴다(옛 저장 파일 호환).
    /// </summary>
    public string TitleKey { get; set; } = "";
    /// <summary>실행 파일 전체 경로. 창 찾기와 실행의 기준이다.</summary>
    public string ExePath { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string? CustomIconPng { get; set; }
    public bool InTabGroup { get; set; } = true;
    public long ViewedTimeTicks { get; set; }
    public bool PinnedInLayout { get; set; }
    public int FrameScalePercent { get; set; } = 100;
    public int SlotCount { get; set; } = 2;
    public List<Guid?> LayoutItems { get; set; } = new();
    /// <summary>알림을 감시할 지정 영역(ROI). 없으면 null — 옛 저장 파일에는 없어도 그대로 읽힌다.</summary>
    public WatchRegion? AlertRegion { get; set; }

    public bool IsWeb => string.Equals(Kind, "web", StringComparison.OrdinalIgnoreCase);
    public bool IsLayout => string.Equals(Kind, "layout", StringComparison.OrdinalIgnoreCase);
}

/// <summary>저장 파일 전체 모양.</summary>
public sealed class SavedState
{
    public List<Destination> Destinations { get; set; } = new();
    public List<UsageSession> UsageLog { get; set; } = new();
    public double Left { get; set; } = 80;
    public double Top { get; set; } = 80;
    public double Width { get; set; } = 1100;
    public double Height { get; set; } = 760;
    /// <summary>맨 위에 고정 여부. 기본은 켜짐.</summary>
    public bool Topmost { get; set; } = true;
    public bool DirectKeysEnabled { get; set; }
    public int LayoutSlots { get; set; } = 1;
}

public sealed class UsageSession
{
    public string DestinationName { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public long ViewedTimeTicks { get; set; }
}
