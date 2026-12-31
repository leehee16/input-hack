using System.Text.Json;
using InputHack;
using Xunit;

namespace InputHack.Tests;

public class ShortcutSettingTests
{
    [Fact]
    public void Defaults_AreCtrlPeriodAndCtrlComma()
    {
        ShortcutSetting next = ShortcutSetting.DefaultNext;
        ShortcutSetting previous = ShortcutSetting.DefaultPrevious;

        Assert.Equal("Ctrl + .", next.DisplayText);
        Assert.Equal("Ctrl + ,", previous.DisplayText);
        Assert.Equal(0x0002u | 0x4000u, next.HotkeyModifiers);
        Assert.Equal(0x0002u | 0x4000u, previous.HotkeyModifiers);
        Assert.Equal(0xBEu, next.VirtualKey);
        Assert.Equal(0xBCu, previous.VirtualKey);
        Assert.True(next.IsValid);
        Assert.True(previous.IsValid);
        Assert.False(next.Matches(previous));
    }

    [Theory]
    [InlineData(ShortcutSetting.ModAlt, 0xC0u, "Alt + `")]
    [InlineData(ShortcutSetting.ModControl | ShortcutSetting.ModShift, 0x4Bu, "Ctrl + Shift + K")]
    [InlineData(ShortcutSetting.ModWin, 0x70u, "Win + F1")]
    [InlineData(ShortcutSetting.ModControl, 0x31u, "Ctrl + 1")]
    [InlineData(ShortcutSetting.ModControl, 0x09u, "Ctrl + Tab")]
    [InlineData(ShortcutSetting.ModAlt, 0x20u, "Alt + Space")]
    [InlineData(ShortcutSetting.ModControl, 0x2EU, "Ctrl + Delete")]
    public void DisplayText_FormatsReadableCombination(uint modifiers, uint virtualKey, string expected)
    {
        var setting = new ShortcutSetting { Modifiers = modifiers, VirtualKey = virtualKey };

        Assert.True(setting.IsValid);
        Assert.Equal(expected, setting.DisplayText);
    }

    [Theory]
    [InlineData(0u, 0xBEu)]                        // 수정자 없음
    [InlineData(0x4000u, 0xBEu)]                   // MOD_NOREPEAT만 있고 지원 수정자 없음
    [InlineData(ShortcutSetting.ModControl, 0u)]   // 가상 키 없음
    [InlineData(ShortcutSetting.ModControl, 0x11u)] // Ctrl을 메인 키로
    [InlineData(ShortcutSetting.ModAlt, 0x5Bu)]    // Win 키를 메인 키로
    [InlineData(0x0100u, 0xBEu)]                   // 지원하지 않는 비트
    public void IsValid_RejectsInvalidCombinations(uint modifiers, uint virtualKey)
    {
        var setting = new ShortcutSetting { Modifiers = modifiers, VirtualKey = virtualKey };

        Assert.False(setting.IsValid);
    }

    [Theory]
    [InlineData(0u, 0x7Cu, "F13")]                        // F13 단독 허용
    [InlineData(0u, 0x87u, "F24")]                        // F24 단독 허용
    [InlineData(ShortcutSetting.ModControl, 0x7Cu, "Ctrl + F13")]
    [InlineData(ShortcutSetting.ModAlt | ShortcutSetting.ModShift, 0x87u, "Alt + Shift + F24")]
    public void F13ToF24_StandaloneAndCombined_AreValid(uint modifiers, uint virtualKey, string expected)
    {
        var setting = new ShortcutSetting { Modifiers = modifiers, VirtualKey = virtualKey };

        Assert.True(ShortcutSetting.IsStandaloneFunctionKey(virtualKey));
        Assert.True(setting.IsValid);
        Assert.Equal(expected, setting.DisplayText);
        Assert.Equal(modifiers | ShortcutSetting.ModNoRepeat, setting.HotkeyModifiers);
    }

    [Theory]
    [InlineData(0u, 0x70u)]   // F1 단독 불허
    [InlineData(0u, 0x7Bu)]   // F12 단독 불허
    [InlineData(0u, 0x88u)]   // F24 옆 키(단독 대상 아님)
    [InlineData(0u, 0x41u)]   // A 단독 불허
    [InlineData(0x0100u, 0x7Cu)] // F13이어도 지원하지 않는 수정자 비트가 있으면 불허
    public void Standalone_OnlyAllowedForF13ToF24(uint modifiers, uint virtualKey)
    {
        var setting = new ShortcutSetting { Modifiers = modifiers, VirtualKey = virtualKey };

        Assert.False(ShortcutSetting.IsValidCombination(modifiers, virtualKey));
        Assert.False(setting.IsValid);
    }

    [Fact]
    public void Normalize_KeepsStandaloneF13ToF24()
    {
        var standalone = new ShortcutSetting { Modifiers = 0, VirtualKey = 0x7C };

        ShortcutSetting kept = ShortcutSetting.Normalize(standalone, ShortcutSetting.DefaultNext);

        Assert.NotSame(standalone, kept);
        Assert.Equal("F13", kept.DisplayText);
        Assert.Equal(0u, kept.Modifiers);
        Assert.Equal(0x7Cu, kept.VirtualKey);
    }

    [Fact]
    public void SavedState_RoundTripsStandaloneF13ToF24()
    {
        var state = new SavedState
        {
            NextShortcut = new ShortcutSetting { Modifiers = 0, VirtualKey = 0x7C },
            PreviousShortcut = new ShortcutSetting { Modifiers = ShortcutSetting.ModControl, VirtualKey = 0x87 },
        };

        string json = JsonSerializer.Serialize(state);
        SavedState? restored = JsonSerializer.Deserialize<SavedState>(json);

        Assert.NotNull(restored);
        restored!.NormalizeShortcuts();
        Assert.Equal("F13", restored.NextShortcut.DisplayText);
        Assert.Equal("Ctrl + F24", restored.PreviousShortcut.DisplayText);
        Assert.True(restored.NextShortcut.IsValid);
        Assert.True(restored.PreviousShortcut.IsValid);
    }

    [Fact]
    public void Normalize_FallsBackToDefaultAndReturnsCopy()
    {
        var valid = new ShortcutSetting { Modifiers = ShortcutSetting.ModAlt, VirtualKey = 0xC0 };

        ShortcutSetting kept = ShortcutSetting.Normalize(valid, ShortcutSetting.DefaultNext);
        Assert.Equal("Alt + `", kept.DisplayText);
        Assert.NotSame(valid, kept);

        var invalid = new ShortcutSetting { Modifiers = 0, VirtualKey = 0 };
        Assert.Equal("Ctrl + .", ShortcutSetting.Normalize(invalid, ShortcutSetting.DefaultNext).DisplayText);
        Assert.Equal("Ctrl + ,", ShortcutSetting.Normalize(null, ShortcutSetting.DefaultPrevious).DisplayText);
    }

    [Fact]
    public void SavedState_OldJson_GetsDefaultShortcuts()
    {
        const string oldJson = """{ "Destinations": [], "Topmost": true, "DirectKeysEnabled": true }""";

        SavedState? state = JsonSerializer.Deserialize<SavedState>(oldJson);

        Assert.NotNull(state);
        Assert.Equal("Ctrl + .", state!.NextShortcut.DisplayText);
        Assert.Equal("Ctrl + ,", state.PreviousShortcut.DisplayText);
    }

    [Fact]
    public void SavedState_RoundTripsCustomShortcuts()
    {
        var state = new SavedState
        {
            NextShortcut = new ShortcutSetting { Modifiers = ShortcutSetting.ModAlt, VirtualKey = 0xC0 },
            PreviousShortcut = new ShortcutSetting { Modifiers = ShortcutSetting.ModAlt, VirtualKey = 0xDE },
        };

        string json = JsonSerializer.Serialize(state);
        SavedState? restored = JsonSerializer.Deserialize<SavedState>(json);

        Assert.NotNull(restored);
        Assert.Equal("Alt + `", restored!.NextShortcut.DisplayText);
        Assert.Equal("Alt + '", restored.PreviousShortcut.DisplayText);
        Assert.Equal(ShortcutSetting.ModAlt, restored.NextShortcut.Modifiers);
        Assert.Equal(0xC0u, restored.NextShortcut.VirtualKey);
    }

    [Fact]
    public void SavedState_OldRemovedFields_AreIgnoredWithoutError()
    {
        // 예전 저장 파일의 InTabGroup·AlertRegion(제외 그룹·캡처 알림)·DirectKeysEnabled 필드가 남아 있어도 오류 없이 읽는다.
        const string oldJson = """
        {
          "Destinations": [
            {
              "Name": "Google", "Kind": "web", "Url": "https://google.com",
              "InTabGroup": false, "DirectKeysEnabled": true,
              "AlertRegion": { "X": 0.1, "Y": 0.2, "W": 0.3, "H": 0.4, "Enabled": true, "Mode": "Settled", "Sensitivity": "High" }
            }
          ],
          "DirectKeysEnabled": true
        }
        """;

        SavedState? state = JsonSerializer.Deserialize<SavedState>(oldJson);

        Assert.NotNull(state);
        Assert.Single(state!.Destinations);
        Destination destination = state.Destinations[0];
        Assert.Equal("Google", destination.Name);
        Assert.True(destination.IsWeb);
        Assert.False(destination.UsesWebEventAlerts);
    }

    [Fact]
    public void SavedState_DoesNotWriteComputedShortcutFields()
    {
        string json = JsonSerializer.Serialize(new SavedState());

        Assert.Contains("\"NextShortcut\"", json);
        Assert.Contains("\"PreviousShortcut\"", json);
        Assert.DoesNotContain("\"DisplayText\"", json);
        Assert.DoesNotContain("\"HotkeyModifiers\"", json);
        Assert.DoesNotContain("\"IsValid\"", json);
    }

    [Fact]
    public void NormalizeShortcuts_ResetsInvalidAndDuplicateValues()
    {
        var state = new SavedState
        {
            NextShortcut = new ShortcutSetting { Modifiers = 0, VirtualKey = 0 },
            PreviousShortcut = new ShortcutSetting { Modifiers = 0, VirtualKey = 0 },
        };

        state.NormalizeShortcuts();

        Assert.Equal("Ctrl + .", state.NextShortcut.DisplayText);
        Assert.Equal("Ctrl + ,", state.PreviousShortcut.DisplayText);

        state.NextShortcut = new ShortcutSetting { Modifiers = ShortcutSetting.ModAlt, VirtualKey = 0xC0 };
        state.PreviousShortcut = new ShortcutSetting { Modifiers = ShortcutSetting.ModAlt, VirtualKey = 0xC0 };

        state.NormalizeShortcuts();

        Assert.Equal("Alt + `", state.NextShortcut.DisplayText);
        Assert.Equal("Ctrl + ,", state.PreviousShortcut.DisplayText);

        state.NextShortcut = new ShortcutSetting { Modifiers = ShortcutSetting.ModControl, VirtualKey = 0xBC };
        state.PreviousShortcut = new ShortcutSetting { Modifiers = ShortcutSetting.ModControl, VirtualKey = 0xBC };

        state.NormalizeShortcuts();

        Assert.False(state.NextShortcut.Matches(state.PreviousShortcut));
        Assert.True(state.NextShortcut.IsValid);
        Assert.True(state.PreviousShortcut.IsValid);
    }

    [Fact]
    public void SavedState_InvalidShortcutObjectsLoadAfterNormalize()
    {
        const string json = """
            { "NextShortcut": { "Modifiers": 0, "VirtualKey": 0 }, "PreviousShortcut": null }
            """;

        SavedState? state = JsonSerializer.Deserialize<SavedState>(json);

        Assert.NotNull(state);
        state!.NormalizeShortcuts();
        Assert.Equal("Ctrl + .", state.NextShortcut.DisplayText);
        Assert.Equal("Ctrl + ,", state.PreviousShortcut.DisplayText);
    }
}
