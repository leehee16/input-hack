using System.Text.Json;
using InputHack;
using Xunit;

namespace InputHack.Tests;

public class WatchRegionTests
{
    [Fact]
    public void FromPixelRect_NormalizesWithinArea()
    {
        WatchRegion? region = WatchRegion.FromPixelRect(200, 100, 300, 150, 1000, 500,
            enabled: true, AlertMode.Settled);

        Assert.NotNull(region);
        Assert.Equal(0.2, region!.X, 6);
        Assert.Equal(0.2, region.Y, 6);
        Assert.Equal(0.3, region.W, 6);
        Assert.Equal(0.3, region.H, 6);
        Assert.True(region.Enabled);
        Assert.Equal(AlertMode.Settled, region.Mode);
        Assert.True(region.IsValid);
    }

    [Fact]
    public void FromPixelRect_ClampsToArea()
    {
        WatchRegion? region = WatchRegion.FromPixelRect(-50, -20, 250, 120, 1000, 500,
            enabled: false, AlertMode.Changed);

        Assert.NotNull(region);
        Assert.Equal(0, region!.X, 6);
        Assert.Equal(0, region.Y, 6);
        Assert.Equal(0.2, region.W, 6);
        Assert.Equal(0.2, region.H, 6);
        Assert.False(region.Enabled);
        Assert.Equal(AlertMode.Changed, region.Mode);
        Assert.True(region.IsValid);
    }

    [Theory]
    [InlineData(0, 0, 4, 100)]
    [InlineData(0, 0, 100, 4)]
    [InlineData(0, 0, 0, 100)]
    [InlineData(0, 0, 100, -10)]
    public void FromPixelRect_RejectsTooSmall(double left, double top, double width, double height)
    {
        Assert.Null(WatchRegion.FromPixelRect(left, top, width, height, 1000, 500,
            enabled: true, AlertMode.Settled));
    }

    [Fact]
    public void FromPixelRect_RejectsZeroAreaOrNaN()
    {
        Assert.Null(WatchRegion.FromPixelRect(0, 0, 100, 100, 0, 500, true, AlertMode.Settled));
        Assert.Null(WatchRegion.FromPixelRect(0, 0, 100, 100, 1000, 0, true, AlertMode.Settled));
        Assert.Null(WatchRegion.FromPixelRect(double.NaN, 0, 100, 100, 1000, 500, true, AlertMode.Settled));
    }

    [Theory]
    [InlineData(-0.1, 0.1, 0.2, 0.2)]   // 왼쪽 범위 밖
    [InlineData(0.1, -0.1, 0.2, 0.2)]   // 위쪽 범위 밖
    [InlineData(0.1, 0.1, 0, 0.2)]      // 너비 0
    [InlineData(0.1, 0.1, 0.2, -0.1)]   // 높이 음수
    [InlineData(0.9, 0.1, 0.2, 0.2)]    // 오른쪽으로 넘침
    [InlineData(0.1, 0.9, 0.2, 0.2)]    // 아래로 넘침
    [InlineData(0.1, 0.1, 0.001, 0.2)]  // 최소 크기 미만
    public void IsValid_RejectsInvalidValues(double x, double y, double w, double h)
    {
        var region = new WatchRegion { X = x, Y = y, W = w, H = h };

        Assert.False(region.IsValid);
        Assert.Null(WatchRegion.Normalize(region));
    }

    [Fact]
    public void IsValid_RejectsNaN()
    {
        var region = new WatchRegion { X = double.NaN, Y = 0, W = 0.2, H = 0.2 };

        Assert.False(region.IsValid);
        Assert.Null(WatchRegion.Normalize(region));
    }

    [Fact]
    public void IsValid_AcceptsRegionTouchingEdges()
    {
        var region = new WatchRegion { X = 0.5, Y = 0.5, W = 0.5, H = 0.5 };

        Assert.True(region.IsValid);
        Assert.Same(region, WatchRegion.Normalize(region));
    }

    // 감도 프리셋: 보통(기본) 2.5% · 16/255 · 3회, 민감 0.8% · 10/255 · 2회, 둔감 5% · 24/255 · 3회.
    [Fact]
    public void SensitivityPresets_HaveExpectedThresholdsAndCounts()
    {
        AlertSensitivityPreset high = AlertSensitivityPresets.Get(AlertSensitivity.High);
        Assert.Equal(0.008, high.BusyThreshold, 9);
        Assert.Equal(10, high.ChannelTolerance);
        Assert.Equal(2, high.BusySamples);
        Assert.Equal(2, high.ChangedSamples);
        Assert.Equal("민감 (0.8% · 작은 버튼용)", high.MenuHeader);

        AlertSensitivityPreset normal = AlertSensitivityPresets.Get(AlertSensitivity.Normal);
        Assert.Equal(0.025, normal.BusyThreshold, 9);
        Assert.Equal(16, normal.ChannelTolerance);
        Assert.Equal(3, normal.BusySamples);
        Assert.Equal(2, normal.ChangedSamples);
        Assert.Equal("보통 (2.5% · 기본)", normal.MenuHeader);

        AlertSensitivityPreset low = AlertSensitivityPresets.Get(AlertSensitivity.Low);
        Assert.Equal(0.05, low.BusyThreshold, 9);
        Assert.Equal(24, low.ChannelTolerance);
        Assert.Equal(3, low.BusySamples);
        Assert.Equal(3, low.ChangedSamples);
        Assert.Equal("둔감 (5% · 넓은 화면용)", low.MenuHeader);
    }

    [Fact]
    public void Sensitivity_DefaultsToNormal()
    {
        var region = new WatchRegion { X = 0.1, Y = 0.1, W = 0.2, H = 0.2 };

        Assert.Equal(AlertSensitivity.Normal, AlertSensitivityPresets.Default);
        Assert.Equal(AlertSensitivity.Normal, region.Sensitivity);
        Assert.Equal(AlertSensitivity.Normal, region.Clone().Sensitivity);

        region.Sensitivity = AlertSensitivity.High;
        Assert.Equal(AlertSensitivity.High, region.Clone().Sensitivity);
    }

    [Fact]
    public void Sensitivity_UnknownOrOldSavedValue_FallsBackToNormal()
    {
        Assert.Equal(AlertSensitivity.Normal, AlertSensitivityPresets.Normalize((AlertSensitivity)99));
        Assert.Equal(AlertSensitivity.High, AlertSensitivityPresets.Normalize(AlertSensitivity.High));

        var region = new WatchRegion
        {
            X = 0.1, Y = 0.1, W = 0.2, H = 0.2, Sensitivity = (AlertSensitivity)99,
        };
        Assert.Equal(AlertSensitivity.Normal, WatchRegion.Normalize(region)!.Sensitivity);
    }

    [Fact]
    public void WatchRegion_OldJsonWithoutSensitivity_ReadsAsNormal()
    {
        // 감도 필드가 없던 옛 저장 파일.
        const string oldJson = """{ "X": 0.1, "Y": 0.1, "W": 0.2, "H": 0.2, "Enabled": true, "Mode": "Settled" }""";

        WatchRegion? region = JsonSerializer.Deserialize<WatchRegion>(oldJson);

        Assert.NotNull(region);
        Assert.Equal(AlertSensitivity.Normal, region!.Sensitivity);
        Assert.Equal(AlertSensitivity.Normal, WatchRegion.Normalize(region)!.Sensitivity);
    }

    [Fact]
    public void WatchRegion_SerializesSensitivityAsReadableJson()
    {
        var region = new WatchRegion
        {
            X = 0.1, Y = 0.1, W = 0.2, H = 0.2, Enabled = true, Sensitivity = AlertSensitivity.High,
        };

        string json = JsonSerializer.Serialize(region);

        Assert.Contains("\"Sensitivity\":\"High\"", json);

        WatchRegion? restored = JsonSerializer.Deserialize<WatchRegion>(json);
        Assert.Equal(AlertSensitivity.High, restored!.Sensitivity);
    }

    [Fact]
    public void Normalize_KeepsValidAndResetsUnknownMode()
    {
        var region = new WatchRegion
        {
            X = 0.1, Y = 0.2, W = 0.3, H = 0.4, Enabled = true, Mode = AlertMode.Changed,
        };
        Assert.Same(region, WatchRegion.Normalize(region));

        var unknown = new WatchRegion { X = 0.1, Y = 0.2, W = 0.3, H = 0.4, Mode = (AlertMode)99 };
        WatchRegion? normalized = WatchRegion.Normalize(unknown);

        Assert.NotNull(normalized);
        Assert.Equal(AlertMode.Settled, normalized!.Mode);
    }

    [Fact]
    public void Destination_SerializesAlertRegionAsReadableJson()
    {
        var destination = new Destination
        {
            Name = "ChatGPT",
            Kind = "web",
            Url = "https://chatgpt.com",
            AlertRegion = new WatchRegion
            {
                X = 0.25, Y = 0.5, W = 0.4, H = 0.2, Enabled = true, Mode = AlertMode.Changed,
            },
        };

        string json = JsonSerializer.Serialize(destination);

        Assert.Contains("\"AlertRegion\"", json);
        Assert.Contains("\"Mode\":\"Changed\"", json);
        Assert.Contains("\"Enabled\":true", json);
        Assert.DoesNotContain("\"IsValid\"", json);

        Destination? restored = JsonSerializer.Deserialize<Destination>(json);

        Assert.NotNull(restored?.AlertRegion);
        Assert.Equal(AlertMode.Changed, restored!.AlertRegion!.Mode);
        Assert.Equal(0.25, restored.AlertRegion.X, 6);
        Assert.Equal(0.2, restored.AlertRegion.H, 6);
        Assert.True(restored.AlertRegion.Enabled);
        Assert.True(restored.AlertRegion.IsValid);
    }

    [Fact]
    public void Destination_WithoutAlertRegion_DeserializesToNull()
    {
        const string oldJson = """
            { "Name": "메모장", "Kind": "app", "ExePath": "C:\\Windows\\notepad.exe" }
            """;

        Destination? destination = JsonSerializer.Deserialize<Destination>(oldJson);

        Assert.NotNull(destination);
        Assert.Null(destination!.AlertRegion);
        Assert.Equal("메모장", destination.Name);
        Assert.Null(WatchRegion.Normalize(destination.AlertRegion));
    }

    [Fact]
    public void Destination_InvalidSavedRegion_IsDroppedOnLoad()
    {
        const string json = """
            { "Name": "ChatGPT", "Kind": "web", "Url": "https://chatgpt.com",
              "AlertRegion": { "X": 0.9, "Y": 0.1, "W": 0.5, "H": 0.2, "Enabled": true, "Mode": "Settled" } }
            """;

        Destination? destination = JsonSerializer.Deserialize<Destination>(json);

        Assert.NotNull(destination);
        Assert.NotNull(destination!.AlertRegion);
        destination.AlertRegion = WatchRegion.Normalize(destination.AlertRegion);
        Assert.Null(destination.AlertRegion);
    }

    [Fact]
    public void WatchRegion_Json_ToleratesMissingOrNumericMode()
    {
        const string missingMode = """{ "X": 0.1, "Y": 0.1, "W": 0.2, "H": 0.2, "Enabled": true }""";
        WatchRegion? region = JsonSerializer.Deserialize<WatchRegion>(missingMode);

        Assert.NotNull(region);
        Assert.Equal(AlertMode.Settled, region!.Mode);
        Assert.True(region.Enabled);

        const string numericMode =
            """{ "X": 0.1, "Y": 0.1, "W": 0.2, "H": 0.2, "Enabled": false, "Mode": 1 }""";
        WatchRegion? numeric = JsonSerializer.Deserialize<WatchRegion>(numericMode);

        Assert.NotNull(numeric);
        Assert.Equal(AlertMode.Changed, numeric!.Mode);
        Assert.False(numeric.Enabled);
    }
}
