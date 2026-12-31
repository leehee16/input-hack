namespace InputHack;

/// <summary>
/// 상단 헤더의 업데이트 표시 문구를 만드는 순수 함수 모음.
/// 예: "0.4.5 → 0.5.0", "0.4.5 → 0.5.0 · 42%", "최신 v0.5.0".
/// </summary>
public static class UpdateIndicator
{
    public const string CheckingText = "확인 중…";
    public const string FailedText = "업데이트 확인 실패";
    public const string ApplyFailedText = "업데이트 실패 · 다시 시도";

    /// <summary>버전 문자열을 짧게 다듬는다. "v0.4.5" → "0.4.5", "0.4.5.0" → "0.4.5".</summary>
    public static string FormatVersion(string? version)
    {
        string text = (version ?? string.Empty).Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            text = text[1..];
        if (text.Length == 0)
            return string.Empty;
        if (Version.TryParse(text, out Version? parsed))
        {
            int build = Math.Max(parsed.Build, 0);
            int revision = Math.Max(parsed.Revision, 0);
            return revision == 0
                ? $"{parsed.Major}.{parsed.Minor}.{build}"
                : $"{parsed.Major}.{parsed.Minor}.{build}.{revision}";
        }
        return text;
    }

    /// <summary>새 버전이 있을 때의 간단 표기. 예: "0.4.5 → 0.5.0".</summary>
    public static string Available(string? current, string? target) =>
        $"{FormatVersion(current)} → {FormatVersion(target)}";

    /// <summary>다운로드 중 표기. 예: "0.4.5 → 0.5.0 · 42%".</summary>
    public static string Progress(string? current, string? target, int percent) =>
        $"{Available(current, target)} · {Math.Clamp(percent, 0, 100)}%";

    /// <summary>이미 최신일 때 직접 확인한 경우의 짧은 표기. 예: "최신 v0.5.0".</summary>
    public static string UpToDate(string? current) => $"최신 v{FormatVersion(current)}";
}
