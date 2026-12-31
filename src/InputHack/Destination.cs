namespace InputHack;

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
