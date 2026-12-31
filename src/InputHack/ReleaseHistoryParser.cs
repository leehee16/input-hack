using System.Globalization;
using System.Text.Json;

namespace InputHack;

/// <summary>
/// GitHub Releases API의 릴리스 한 건을 화면에 보여 줄 모양으로 옮긴 값.
/// </summary>
public sealed class ReleaseHistoryEntry
{
    private static readonly TimeSpan KoreaOffset = TimeSpan.FromHours(9);

    public required string TagName { get; init; }

    /// <summary>선행 v를 뗀 버전 문자열(예: v0.4.3 → 0.4.3).</summary>
    public required string Version { get; init; }

    /// <summary>릴리스 이름. 비어 있으면 태그 이름을 쓴다.</summary>
    public required string Title { get; init; }

    /// <summary>릴리스 본문(마크다운 원문). 비어 있으면 안내 문구를 넣는다.</summary>
    public required string Body { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    public required string HtmlUrl { get; init; }

    public bool IsPrerelease { get; init; }

    public bool IsCurrent { get; init; }

    /// <summary>한국 시간(KST) 기준 날짜 표시(yyyy-MM-dd).</summary>
    public string PublishedDate =>
        PublishedAt is { } published
            ? published.ToOffset(KoreaOffset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : string.Empty;
}

/// <summary>
/// GitHub Releases API 응답 JSON 배열을 <see cref="ReleaseHistoryEntry"/> 목록으로 바꾸는 순수 파서.
/// 초안(draft) 릴리스는 제외하고 최신순으로 정렬한다.
/// </summary>
public static class ReleaseHistoryParser
{
    public const string EmptyBodyText = "변경 내용이 기록되지 않았습니다.";

    public static IReadOnlyList<ReleaseHistoryEntry> Parse(string json, string? currentVersion)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new FormatException("릴리스 응답이 비어 있습니다.");

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new FormatException("릴리스 응답이 배열이 아닙니다.");

            string current = NormalizeVersion(currentVersion);
            var entries = new List<ReleaseHistoryEntry>();
            foreach (JsonElement item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;
                if (ReadBool(item, "draft"))
                    continue;

                string tagName = ReadString(item, "tag_name").Trim();
                if (tagName.Length == 0)
                    continue;

                string version = NormalizeVersion(tagName);
                string name = ReadString(item, "name").Trim();
                string body = ReadString(item, "body");
                string htmlUrl = ReadString(item, "html_url").Trim();
                if (htmlUrl.Length == 0)
                    htmlUrl = $"https://github.com/leehee16/input-hack/releases/tag/{Uri.EscapeDataString(tagName)}";

                entries.Add(new ReleaseHistoryEntry
                {
                    TagName = tagName,
                    Version = version,
                    Title = name.Length > 0 ? name : tagName,
                    Body = string.IsNullOrWhiteSpace(body) ? EmptyBodyText : body,
                    PublishedAt = ReadDate(item, "published_at") ?? ReadDate(item, "created_at"),
                    HtmlUrl = htmlUrl,
                    IsPrerelease = ReadBool(item, "prerelease"),
                    IsCurrent = VersionsMatch(version, current),
                });
            }

            return entries
                .OrderByDescending(entry => entry.PublishedAt ?? DateTimeOffset.MinValue)
                .ToList();
        }
        catch (JsonException ex)
        {
            throw new FormatException("릴리스 응답 JSON을 해석하지 못했습니다.", ex);
        }
    }

    public static bool TryParse(string json, string? currentVersion, out IReadOnlyList<ReleaseHistoryEntry> entries)
    {
        try
        {
            entries = Parse(json, currentVersion);
            return true;
        }
        catch (FormatException)
        {
            entries = Array.Empty<ReleaseHistoryEntry>();
            return false;
        }
    }

    /// <summary>
    /// 버전 문자열에서 선행 v를 떼고, 가능하면 숫자 버전의 뒤쪽 0 성분을 정리한다(0.4.3.0 → 0.4.3).
    /// </summary>
    public static string NormalizeVersion(string? version)
    {
        string text = (version ?? string.Empty).Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            text = text[1..];
        if (text.Length == 0)
            return text;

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

    private static bool VersionsMatch(string version, string current)
    {
        if (version.Length == 0 || current.Length == 0)
            return false;

        if (Version.TryParse(version, out Version? left) && Version.TryParse(current, out Version? right))
        {
            return left.Major == right.Major
                && left.Minor == right.Minor
                && Math.Max(left.Build, 0) == Math.Max(right.Build, 0)
                && Math.Max(left.Revision, 0) == Math.Max(right.Revision, 0);
        }

        return string.Equals(version, current, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static bool ReadBool(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static DateTimeOffset? ReadDate(JsonElement element, string propertyName)
    {
        string text = ReadString(element, propertyName);
        if (text.Length == 0)
            return null;
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsed)
            ? parsed
            : null;
    }
}
