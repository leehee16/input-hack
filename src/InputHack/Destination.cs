using System.Text.Json.Serialization;

namespace InputHack;

/// <summary>알림 감지 감도 프리셋.</summary>
public enum AlertSensitivity
{
    /// <summary>보통 — AI 답변 본문용, 기본값 (변화 2.5% · 허용치 16/255 · 연속 3회).</summary>
    Normal = 0,

    /// <summary>민감 — 작은 정지·전송 버튼용 (변화 0.8% · 허용치 10/255 · 연속 2회).</summary>
    High = 1,

    /// <summary>둔감 — 노이즈 많은 넓은 화면용 (변화 5.0% · 허용치 24/255 · 연속 3회).</summary>
    Low = 2,
}

/// <summary>감도 프리셋 하나의 판정 값.</summary>
public readonly record struct AlertSensitivityPreset(
    AlertSensitivity Sensitivity,
    string Name,
    string Hint,
    double BusyThreshold,
    int ChannelTolerance,
    int BusySamples,
    int ChangedSamples)
{
    /// <summary>변화 임계치를 백분율 문자열로. 예: 0.025 → "2.5%".</summary>
    public string ThresholdPercentText =>
        (BusyThreshold * 100).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";

    /// <summary>우클릭 메뉴에 보여 줄 이름. 예: "보통 (2.5% · 기본)".</summary>
    public string MenuHeader => $"{Name} ({ThresholdPercentText} · {Hint})";
}

/// <summary>감도 프리셋별 판정 값 모음. 기본은 <see cref="AlertSensitivity.Normal"/>(보통).</summary>
public static class AlertSensitivityPresets
{
    /// <summary>새 영역·옛 저장 파일에 쓰는 기본 감도.</summary>
    public const AlertSensitivity Default = AlertSensitivity.Normal;

    public static AlertSensitivityPreset Get(AlertSensitivity sensitivity) => sensitivity switch
    {
        AlertSensitivity.High => new(AlertSensitivity.High, "민감", "작은 버튼용", 0.008, 10, 2, 2),
        AlertSensitivity.Low => new(AlertSensitivity.Low, "둔감", "넓은 화면용", 0.05, 24, 3, 3),
        _ => new(AlertSensitivity.Normal, "보통", "기본", 0.025, 16, 3, 2),
    };

    /// <summary>모르는 값이면 기본 감도(Normal)로 되돌린다.</summary>
    public static AlertSensitivity Normalize(AlertSensitivity sensitivity) =>
        Enum.IsDefined(sensitivity) ? sensitivity : Default;
}

/// <summary>
/// 목적지 안에서 알림을 감시할 영역(ROI).
/// 액자(표시 크기 포함) 영역 기준 정규화 좌표(0~1, 좌상단 원점)라서
/// 창 크기·DPI·표시 크기가 바뀌어도 같은 화면 부위를 가리킨다.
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

    /// <summary>
    /// 알림 감지 감도. 기본은 Normal(보통) — 옛 저장 파일에 이 필드가 없어도 Normal로 읽힌다.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AlertSensitivity Sensitivity { get; set; } = AlertSensitivityPresets.Default;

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
        region.Sensitivity = AlertSensitivityPresets.Normalize(region.Sensitivity);
        return region;
    }

    /// <summary>같은 값을 가진 복사본.</summary>
    public WatchRegion Clone() => new()
    {
        X = X, Y = Y, W = W, H = H, Enabled = Enabled, Mode = Mode, Sensitivity = Sensitivity,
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
    /// <summary>목적지 종류: "app", "web".</summary>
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
    public int FrameScalePercent { get; set; } = 100;
    /// <summary>알림을 감시할 지정 영역(ROI). 없으면 null — 옛 저장 파일에는 없어도 그대로 읽힌다.</summary>
    public WatchRegion? AlertRegion { get; set; }
    public bool WebEventAlerts { get; set; }

    public bool IsWeb => string.Equals(Kind, "web", StringComparison.OrdinalIgnoreCase);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UsesWebEventAlerts => IsWeb && WebEventAlerts;
}

/// <summary>
/// 목적지 전환 단축키 하나. 수정자(Modifiers)에는 Windows MOD_ALT/CONTROL/SHIFT/WIN 값만 저장하고,
/// RegisterHotKey에 넘길 때 MOD_NOREPEAT를 더해 키를 누르고 있을 때의 반복 전환을 막는다.
/// </summary>
public sealed class ShortcutSetting
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;
    public const uint SupportedModifiers = ModAlt | ModControl | ModShift | ModWin;
    /// <summary>'.'(OEM_PERIOD) — 기본 다음 목적지 키.</summary>
    public const uint DefaultNextVirtualKey = 0xBE;
    /// <summary>','(OEM_COMMA) — 기본 이전 목적지 키.</summary>
    public const uint DefaultPreviousVirtualKey = 0xBC;

    /// <summary>MOD_ALT/CONTROL/SHIFT/WIN 조합. MOD_NOREPEAT는 저장하지 않는다.</summary>
    public uint Modifiers { get; set; } = ModControl;

    /// <summary>Windows 가상 키 코드. 예: 0xBE = '.', 0xC0 = '`'.</summary>
    public uint VirtualKey { get; set; }

    /// <summary>RegisterHotKey에 넘기는 수정자 값(MOD_NOREPEAT 포함).</summary>
    [JsonIgnore]
    public uint HotkeyModifiers => Modifiers | ModNoRepeat;

    /// <summary>사람이 읽는 표기. 예: "Ctrl + .", "Alt + `".</summary>
    [JsonIgnore]
    public string DisplayText => Format(Modifiers, VirtualKey);

    /// <summary>
    /// 핫키로 등록할 수 있는 조합인지(메인 키가 수정자 키가 아님, 지원 수정자 비트만 사용).
    /// 일반 키는 지원 수정자 1개 이상이 필요하고, F13~F24는 수정자 없이 단독으로도 쓸 수 있다.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => IsValidCombination(Modifiers, VirtualKey);

    public static ShortcutSetting DefaultNext => new() { Modifiers = ModControl, VirtualKey = DefaultNextVirtualKey };
    public static ShortcutSetting DefaultPrevious => new() { Modifiers = ModControl, VirtualKey = DefaultPreviousVirtualKey };

    public static bool IsValidCombination(uint modifiers, uint virtualKey)
    {
        if (virtualKey == 0 || virtualKey > 0xFF || IsModifierKey(virtualKey))
            return false;
        if ((modifiers & ~SupportedModifiers) != 0)
            return false;
        // F13~F24(0x7C~0x87)는 매크로·커스텀 키보드용이라 수정자 없이 단독으로 눌러도 된다.
        // 조합(Ctrl + F13 등)도 그대로 허용된다.
        if (IsStandaloneFunctionKey(virtualKey))
            return true;
        return (modifiers & SupportedModifiers) != 0;
    }

    /// <summary>수정자 없이 단독으로 지정할 수 있는 키인지(F13~F24, VK 0x7C~0x87).</summary>
    public static bool IsStandaloneFunctionKey(uint virtualKey) => virtualKey is >= 0x7C and <= 0x87;

    /// <summary>수정자 키 자체는 메인 키가 될 수 없다.</summary>
    public static bool IsModifierKey(uint virtualKey) =>
        virtualKey is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C ||
        (virtualKey >= 0xA0 && virtualKey <= 0xA5);

    /// <summary>
    /// 저장 파일에서 읽은 값을 정리한다. 유효하지 않으면(null 포함) 기본값의 복사본을 돌려준다.
    /// </summary>
    public static ShortcutSetting Normalize(ShortcutSetting? setting, ShortcutSetting fallback) =>
        setting is { IsValid: true } ? setting.Clone() : fallback.Clone();

    public ShortcutSetting Clone() => new() { Modifiers = Modifiers, VirtualKey = VirtualKey };

    /// <summary>같은 조합인지(지원 수정자와 가상 키가 모두 같음).</summary>
    public bool Matches(ShortcutSetting? other) =>
        other is not null &&
        (Modifiers & SupportedModifiers) == (other.Modifiers & SupportedModifiers) &&
        VirtualKey == other.VirtualKey;

    /// <summary>예: (MOD_CONTROL, 0xBE) → "Ctrl + .", (MOD_ALT, 0xC0) → "Alt + `".</summary>
    public static string Format(uint modifiers, uint virtualKey)
    {
        var parts = new List<string>(5);
        if ((modifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) parts.Add("Alt");
        if ((modifiers & ModShift) != 0) parts.Add("Shift");
        if ((modifiers & ModWin) != 0) parts.Add("Win");
        parts.Add(KeyName(virtualKey));
        return string.Join(" + ", parts);
    }

    /// <summary>가상 키 코드를 사람이 읽는 이름으로 바꾼다. 모르는 키는 "키 0xNN".</summary>
    public static string KeyName(uint virtualKey)
    {
        if (virtualKey is >= 0x41 and <= 0x5A) return ((char)virtualKey).ToString();   // A-Z
        if (virtualKey is >= 0x30 and <= 0x39) return ((char)virtualKey).ToString();   // 0-9
        if (virtualKey is >= 0x70 and <= 0x87) return $"F{virtualKey - 0x6F}";         // F1-F24
        if (virtualKey is >= 0x60 and <= 0x69) return $"Num {virtualKey - 0x60}";       // Num 0-9
        return virtualKey switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x14 => "Caps Lock",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "Page Up",
            0x22 => "Page Down",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            0x2D => "Insert",
            0x2E => "Delete",
            0x6A => "Num *",
            0x6B => "Num +",
            0x6D => "Num -",
            0x6E => "Num .",
            0x6F => "Num /",
            0x90 => "Num Lock",
            0x91 => "Scroll Lock",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            0xE2 => "\\",
            _ => $"키 0x{virtualKey:X2}",
        };
    }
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
    /// <summary>숫자·Tab 강제 키(저수준 키보드 훅) 사용. 명시적으로 기본 꺼짐.</summary>
    public bool DirectKeysEnabled { get; set; } = false;
    /// <summary>다음 목적지 전환 단축키. 기본 Ctrl + .</summary>
    public ShortcutSetting NextShortcut { get; set; } = ShortcutSetting.DefaultNext;
    /// <summary>이전 목적지 전환 단축키. 기본 Ctrl + ,</summary>
    public ShortcutSetting PreviousShortcut { get; set; } = ShortcutSetting.DefaultPrevious;

    /// <summary>
    /// 로드한 단축키 설정을 정리한다. 잘못된 값은 기본값으로 되돌리고,
    /// 두 전환 키가 같으면 이전 키를 기본값으로 바꾼다(기본값끼리 겹치면 둘 다 기본값).
    /// </summary>
    public void NormalizeShortcuts()
    {
        NextShortcut = ShortcutSetting.Normalize(NextShortcut, ShortcutSetting.DefaultNext);
        PreviousShortcut = ShortcutSetting.Normalize(PreviousShortcut, ShortcutSetting.DefaultPrevious);
        if (NextShortcut.Matches(PreviousShortcut))
            PreviousShortcut = ShortcutSetting.DefaultPrevious;
        if (NextShortcut.Matches(PreviousShortcut))
            NextShortcut = ShortcutSetting.DefaultNext;
    }
}

public sealed class UsageSession
{
    public string DestinationName { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public long ViewedTimeTicks { get; set; }
}
