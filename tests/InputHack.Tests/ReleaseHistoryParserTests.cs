using InputHack;
using Xunit;

namespace InputHack.Tests;

public class ReleaseHistoryParserTests
{
    private const string SampleJson = """
        [
          {
            "tag_name": "v0.4.3",
            "name": "탭윈도우 0.4.3",
            "draft": false,
            "prerelease": false,
            "published_at": "2026-12-31T12:47:03Z",
            "html_url": "https://github.com/leehee16/input-hack/releases/tag/v0.4.3",
            "body": "## 변경\n- 버그 수정"
          },
          {
            "tag_name": "v0.4.2",
            "name": "탭윈도우 0.4.2",
            "draft": false,
            "prerelease": false,
            "published_at": "2026-12-31T12:32:46Z",
            "html_url": "https://github.com/leehee16/input-hack/releases/tag/v0.4.2",
            "body": "- 이전 버전"
          }
        ]
        """;

    [Fact]
    public void Parse_MapsReleaseFields()
    {
        IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(SampleJson, "0.4.3");

        Assert.Equal(2, entries.Count);

        ReleaseHistoryEntry latest = entries[0];
        Assert.Equal("v0.4.3", latest.TagName);
        Assert.Equal("0.4.3", latest.Version);
        Assert.Equal("탭윈도우 0.4.3", latest.Title);
        Assert.Equal("## 변경\n- 버그 수정", latest.Body);
        Assert.Equal("https://github.com/leehee16/input-hack/releases/tag/v0.4.3", latest.HtmlUrl);
        Assert.Equal("2026-12-31", latest.PublishedDate);
        Assert.False(latest.IsPrerelease);
        Assert.True(latest.IsCurrent);

        ReleaseHistoryEntry previous = entries[1];
        Assert.Equal("0.4.2", previous.Version);
        Assert.False(previous.IsCurrent);
    }

    [Fact]
    public void Parse_ExcludesDraftReleases()
    {
        const string json = """
            [
              {
                "tag_name": "v0.4.4",
                "name": "다음 버전",
                "draft": true,
                "prerelease": false,
                "published_at": "2026-12-31T13:00:00Z",
                "html_url": "https://github.com/leehee16/input-hack/releases/tag/v0.4.4",
                "body": "초안"
              },
              {
                "tag_name": "v0.4.3",
                "name": "탭윈도우 0.4.3",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-31T12:47:03Z",
                "html_url": "https://github.com/leehee16/input-hack/releases/tag/v0.4.3",
                "body": "공개"
              }
            ]
            """;

        IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(json, "0.4.3");

        Assert.Single(entries);
        Assert.Equal("v0.4.3", entries[0].TagName);
    }

    [Theory]
    [InlineData("v0.4.3", "0.4.3", true)]
    [InlineData("v0.4.3", "0.4.3.0", true)]
    [InlineData("v0.4.3", "v0.4.3", true)]
    [InlineData("v0.4.3", "0.4.2", false)]
    [InlineData("v0.4.3", null, false)]
    [InlineData("v0.4.3", "", false)]
    [InlineData("v0.5.0-beta.1", "0.5.0", false)]
    public void Parse_MatchesCurrentVersion(string tag, string? currentVersion, bool expected)
    {
        string json = $$"""
            [
              {
                "tag_name": "{{tag}}",
                "name": "릴리스",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-31T12:47:03Z",
                "html_url": "https://github.com/leehee16/input-hack/releases/tag/{{tag}}",
                "body": "본문"
              }
            ]
            """;

        IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(json, currentVersion);

        Assert.Single(entries);
        Assert.Equal(expected, entries[0].IsCurrent);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"   \"")]
    public void Parse_EmptyBodyFallsBackToGuidanceText(string bodyJson)
    {
        string json = $$"""
            [
              {
                "tag_name": "v0.4.3",
                "name": "탭윈도우 0.4.3",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-31T12:47:03Z",
                "html_url": "https://github.com/leehee16/input-hack/releases/tag/v0.4.3",
                "body": {{bodyJson}}
              }
            ]
            """;

        IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(json, null);

        Assert.Equal(ReleaseHistoryParser.EmptyBodyText, entries[0].Body);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"   \"")]
    public void Parse_MissingOrEmptyNameFallsBackToTagName(string nameJson)
    {
        string json = $$"""
            [
              {
                "tag_name": "v0.4.3",
                "name": {{nameJson}},
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-31T12:47:03Z",
                "html_url": "https://github.com/leehee16/input-hack/releases/tag/v0.4.3",
                "body": "본문"
              }
            ]
            """;

        IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(json, null);

        Assert.Equal("v0.4.3", entries[0].Title);
    }

    [Fact]
    public void Parse_MissingNamePropertyFallsBackToTagName()
    {
        const string json = """
            [
              {
                "tag_name": "v0.4.3",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-31T12:47:03Z",
                "html_url": "https://github.com/leehee16/input-hack/releases/tag/v0.4.3",
                "body": "본문"
              }
            ]
            """;

        IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(json, null);

        Assert.Equal("v0.4.3", entries[0].Title);
    }

    [Fact]
    public void Parse_UsesKoreaTimeDate()
    {
        const string json = """
            [
              {
                "tag_name": "v0.4.3",
                "name": "탭윈도우 0.4.3",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-31T15:30:00Z",
                "html_url": "https://github.com/leehee16/input-hack/releases/tag/v0.4.3",
                "body": "본문"
              }
            ]
            """;

        IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(json, null);

        Assert.Equal("2027-01-01", entries[0].PublishedDate);
    }

    [Fact]
    public void Parse_SortsNewestFirst()
    {
        const string json = """
            [
              {
                "tag_name": "v0.4.0",
                "name": "0.4.0",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-31T10:00:00Z",
                "html_url": "https://example.com/0.4.0",
                "body": "old"
              },
              {
                "tag_name": "v0.4.3",
                "name": "0.4.3",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-31T12:00:00Z",
                "html_url": "https://example.com/0.4.3",
                "body": "new"
              },
              {
                "tag_name": "v0.4.2",
                "name": "0.4.2",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-31T11:00:00Z",
                "html_url": "https://example.com/0.4.2",
                "body": "mid"
              }
            ]
            """;

        IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(json, null);

        Assert.Equal("v0.4.3,v0.4.2,v0.4.0", string.Join(",", entries.Select(entry => entry.TagName)));
    }

    [Fact]
    public void Parse_PrereleaseFlagIsPreserved()
    {
        const string json = """
            [
              {
                "tag_name": "v0.5.0-beta.1",
                "name": "0.5.0 베타",
                "draft": false,
                "prerelease": true,
                "published_at": "2026-12-31T12:00:00Z",
                "html_url": "https://example.com/beta",
                "body": "베타"
              }
            ]
            """;

        IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(json, "0.4.3");

        Assert.True(entries[0].IsPrerelease);
        Assert.Equal("0.5.0-beta.1", entries[0].Version);
    }

    [Fact]
    public void Parse_MissingHtmlUrlFallsBackToTagPage()
    {
        const string json = """
            [
              {
                "tag_name": "v0.4.3",
                "name": "탭윈도우 0.4.3",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-12-31T12:00:00Z",
                "body": "본문"
              }
            ]
            """;

        IReadOnlyList<ReleaseHistoryEntry> entries = ReleaseHistoryParser.Parse(json, null);

        Assert.Equal("https://github.com/leehee16/input-hack/releases/tag/v0.4.3", entries[0].HtmlUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not json")]
    [InlineData("{\"message\": \"API rate limit exceeded\"}")]
    [InlineData("null")]
    public void TryParse_InvalidJsonReturnsFalse(string json)
    {
        bool ok = ReleaseHistoryParser.TryParse(json, "0.4.3", out IReadOnlyList<ReleaseHistoryEntry> entries);

        Assert.False(ok);
        Assert.Empty(entries);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{not json")]
    [InlineData("{\"message\": \"API rate limit exceeded\"}")]
    public void Parse_InvalidJsonThrowsFormatException(string json)
    {
        Assert.Throws<FormatException>(() => ReleaseHistoryParser.Parse(json, "0.4.3"));
    }

    [Theory]
    [InlineData("v0.4.3", "0.4.3")]
    [InlineData("0.4.3.0", "0.4.3")]
    [InlineData("V0.4.3", "0.4.3")]
    [InlineData("0.4", "0.4.0")]
    [InlineData("0.4.3.1", "0.4.3.1")]
    [InlineData(null, "")]
    public void NormalizeVersion_StripsLeadingVAndTrailingZeroes(string? input, string expected)
    {
        Assert.Equal(expected, ReleaseHistoryParser.NormalizeVersion(input));
    }
}
