using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace InputHack;

/// <summary>등록된 목적지 하나. 아이콘 줄의 항목이다.</summary>
public sealed class Destination
{
    private const string EmptyKind = "empty";
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? TabName { get; set; }
    public string? CustomName { get; set; }
    public string? Note { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(CustomName) ? DefaultDisplayName : CustomName;

    internal string DefaultDisplayName => TabName ?? Name;
    /// <summary>목적지 종류: "app", "web".</summary>
    public string Kind { get; set; } = "app";
    /// <summary>웹 목적지 주소. Kind가 "web"일 때 쓴다.</summary>
    public string Url { get; set; } = "";
    /// <summary>등록할 때 본 창 제목. 창을 다시 찾을 때 정확 일치를 우선한다.</summary>
    public string WindowTitle { get; set; } = "";
    /// <summary>
    /// 제목에서 뽑은 구분용 핵심 부분(사이트/앱 이름 쪽).
    /// 같은 실행 파일 창이 여럿일 때 제목에 이 부분이 든 창을 찾는다.
    /// 비어 있으면 WindowTitle에서 뽑아 쓴다.
    /// </summary>
    public string TitleKey { get; set; } = "";
    /// <summary>실행 파일 전체 경로. 창 찾기와 실행의 기준이다.</summary>
    public string ExePath { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string? WorkingDirectory { get; set; }
    public string? CustomIconPng { get; set; }
    public long ViewedTimeTicks { get; set; }
    /// <summary>액자 너비와 높이에 대한 목적지 표시 크기의 백분율.</summary>
    public int FrameScalePercent { get; set; } = 100;
    public FramePlacement? FramePlacement { get; set; }
    public Destination? SecondWindow { get; set; }
    public WindowPreview? Preview { get; set; }
    /// <summary>웹 탭의 이벤트 기반 알림(제목 읽지 않은 개수·DOM 이벤트·사이트 알림) 사용 여부.</summary>
    public bool WebEventAlerts { get; set; }
    /// <summary>
    /// 전환 단축키와 사이드바 위쪽 그룹에 포함할지 여부.
    /// </summary>
    public bool InCycle { get; set; } = true;
    public bool InBottomGroup { get; set; }

    public bool IsWeb => string.Equals(Kind, "web", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore]
    public bool IsEmpty => string.Equals(Kind, EmptyKind, StringComparison.Ordinal);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UsesWebEventAlerts => IsWeb && WebEventAlerts;

    internal static Destination FromWindow(OpenWindow window) => new()
    {
        Name = window.Title,
        WindowTitle = window.Title,
        TitleKey = window.Title,
        ExePath = window.ExePath,
    };

    public void AttachContent(Destination content)
    {
        TabName ??= Name;
        Name = content.Name;
        Kind = content.Kind;
        Url = content.Url;
        WindowTitle = content.WindowTitle;
        TitleKey = content.TitleKey;
        ExePath = content.ExePath;
        Arguments = content.Arguments;
        WorkingDirectory = content.WorkingDirectory;
        WebEventAlerts = content.WebEventAlerts;
    }

    public void DetachContent()
    {
        TabName = DefaultDisplayName;
        SecondWindow = null;
        Preview = null;
        AttachContent(new Destination { Kind = EmptyKind });
    }

    internal Destination? GetPreviewSource()
    {
        if (Preview is not { Region.IsValid: true } preview)
            return null;
        Destination? source = preview.SourceId == Id ? this : SecondWindow;
        return source is { IsWeb: false, IsEmpty: false } && source.Id == preview.SourceId &&
            source.GetContentId() == preview.ContentId ? source : null;
    }

    public string? GetContentId()
    {
        if (IsEmpty)
            return null;

        // 식별 기준이 되는 주소와 실행 인자를 사용 기록에 그대로 복사하지 않는다.
        string identity = IsWeb
            ? $"web\0{(Uri.TryCreate(Url, UriKind.Absolute, out Uri? address) ? address.AbsoluteUri : Url)}"
            : $"app\0{ExePath.ToUpperInvariant()}\0{TitleKey.ToUpperInvariant()}\0{Arguments}\0{WorkingDirectory?.ToUpperInvariant()}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    public FramePlacement GetFramePlacement()
    {
        double scale = Math.Clamp(FrameScalePercent, 55, 100) / 100d;
        double inset = (1 - scale) / 2;
        return FramePlacement is { IsValid: true } placement
            ? placement
            : new FramePlacement(inset, inset, scale, scale);
    }
}

public sealed record WindowPreview(Guid SourceId, string ContentId, FramePlacement Region);

/// <summary>오른쪽 액자 영역에 대한 위치와 크기의 비율.</summary>
public sealed record FramePlacement(double Left, double Top, double Width, double Height)
{
    [JsonIgnore]
    public bool IsValid => Left >= 0 && Top >= 0 && Width > 0 && Height > 0 &&
        Left + Width <= 1 + 1e-9 && Top + Height <= 1 + 1e-9;

    internal static (FramePlacement Left, FramePlacement Right) SplitHorizontally(double gutterRatio)
    {
        double half = (1 - gutterRatio) / 2;
        return (new FramePlacement(0, 0, half, 1), new FramePlacement(1 - half, 0, half, 1));
    }

    internal FramePlacement Resize(double width, double height)
    {
        double maxWidth = 1 - Left;
        double maxHeight = 1 - Top;
        return this with
        {
            Width = Math.Clamp(width, Math.Min(Math.Min(0.12, Width), maxWidth), maxWidth),
            Height = Math.Clamp(height, Math.Min(Math.Min(0.12, Height), maxHeight), maxHeight),
        };
    }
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
    public List<NoteEntry> NoteLog { get; set; } = new();
    public double Left { get; set; } = 80;
    public double Top { get; set; } = 80;
    public double Width { get; set; } = 1100;
    public double Height { get; set; } = 760;
    public double SidebarFraction { get; set; } = 380d / 1092;
    /// <summary>맨 위에 고정 여부. 기본은 켜짐.</summary>
    public bool Topmost { get; set; } = true;
    /// <summary>다음 목적지 전환 단축키. 기본 Ctrl + .</summary>
    public ShortcutSetting NextShortcut { get; set; } = ShortcutSetting.DefaultNext;
    /// <summary>이전 목적지 전환 단축키. 기본 Ctrl + ,</summary>
    public ShortcutSetting PreviousShortcut { get; set; } = ShortcutSetting.DefaultPrevious;

    internal bool UpdateNote(Destination destination, string text, DateTimeOffset changedAt)
    {
        string? note = string.IsNullOrWhiteSpace(text) ? null : text;
        if (destination.Note == note || !Destinations.Contains(destination))
            return false;

        destination.Note = note;
        NoteLog.Add(new NoteEntry(destination.Id, destination.DisplayName, destination.GetContentId(), changedAt, note));
        return true;
    }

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

public sealed record NoteEntry(Guid DestinationId, string DestinationName, string? ContentId,
    DateTimeOffset ChangedAt, string? Text);

public sealed class UsageSession
{
    public Guid? DestinationId { get; set; }
    public string DestinationName { get; set; } = "";
    public string? ContentId { get; set; }
    public string? ContentName { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public long ViewedTimeTicks { get; set; }
}
