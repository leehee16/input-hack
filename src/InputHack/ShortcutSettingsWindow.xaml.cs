using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace InputHack;

/// <summary>
/// 목적지 전환 단축키(다음/이전)와 숫자·Tab 강제 키를 설정하는 작은 창.
/// 키 상자를 누른 뒤 원하는 조합을 누르면 캡처하고, 저장할 때 MainWindow의 적용 함수가
/// 등록 실패(다른 프로그램 사용 중 등)를 돌려주면 이 창에 바로 보여 주고 열어 둔다.
/// </summary>
public partial class ShortcutSettingsWindow : Window
{
    private const string CaptureHint = "키를 누르세요…";

    private readonly Func<ShortcutSetting, ShortcutSetting, bool, Task<string?>> _apply;
    private ShortcutSetting _next;
    private ShortcutSetting _previous;
    private TextBox? _captureBox;
    private bool _saving;

    public ShortcutSettingsWindow(ShortcutSetting next, ShortcutSetting previous, bool directKeysEnabled,
        Func<ShortcutSetting, ShortcutSetting, bool, Task<string?>> apply)
    {
        InitializeComponent();
        _apply = apply;
        _next = ShortcutSetting.Normalize(next, ShortcutSetting.DefaultNext);
        _previous = ShortcutSetting.Normalize(previous, ShortcutSetting.DefaultPrevious);
        DirectKeysCheck.IsChecked = directKeysEnabled;
        RefreshBoxText();
    }

    // ---------- 키 조합 캡처 ----------

    private void ShortcutBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBox box)
            return;
        box.Focus();
        BeginCapture(box);
        e.Handled = true;
    }

    private void ShortcutBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box && ReferenceEquals(_captureBox, box))
            EndCapture();
    }

    private void ShortcutBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_saving || sender is not TextBox box)
            return;
        if (!ReferenceEquals(_captureBox, box))
            BeginCapture(box);

        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.ImeProcessed)
            key = e.ImeProcessedKey;
        if (key == Key.None || IsModifierKey(key))
        {
            box.Text = CaptureHint;
            return;
        }
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            EndCapture();
            return;
        }

        uint modifiers = CurrentModifiers();
        uint virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (!ShortcutSetting.IsValidCombination(modifiers, virtualKey))
        {
            ShowError(modifiers == 0 && !ShortcutSetting.IsStandaloneFunctionKey(virtualKey)
                ? "Ctrl, Alt, Shift 중 하나를 함께 눌러 주세요. (F13~F24는 단독으로도 지정할 수 있어요.)"
                : "이 키 조합은 단축키로 쓸 수 없습니다.");
            return;
        }

        var setting = new ShortcutSetting { Modifiers = modifiers, VirtualKey = virtualKey };
        if (ReferenceEquals(box, NextBox))
            _next = setting;
        else
            _previous = setting;
        ClearError();
        EndCapture();
    }

    private static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System;

    private static uint CurrentModifiers()
    {
        ModifierKeys modifiers = Keyboard.Modifiers;
        uint flags = 0;
        if ((modifiers & ModifierKeys.Control) != 0) flags |= ShortcutSetting.ModControl;
        if ((modifiers & ModifierKeys.Alt) != 0) flags |= ShortcutSetting.ModAlt;
        if ((modifiers & ModifierKeys.Shift) != 0) flags |= ShortcutSetting.ModShift;
        if ((modifiers & ModifierKeys.Windows) != 0) flags |= ShortcutSetting.ModWin;
        return flags;
    }

    private void BeginCapture(TextBox box)
    {
        _captureBox = box;
        ClearError();
        box.Text = CaptureHint;
    }

    private void EndCapture()
    {
        _captureBox = null;
        RefreshBoxText();
    }

    private void RefreshBoxText()
    {
        NextBox.Text = _next.DisplayText;
        PreviousBox.Text = _previous.DisplayText;
    }

    // ---------- 버튼 ----------

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        _next = ShortcutSetting.DefaultNext;
        _previous = ShortcutSetting.DefaultPrevious;
        _captureBox = null;
        ClearError();
        RefreshBoxText();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving)
            return;
        _captureBox = null;
        RefreshBoxText();
        if (!_next.IsValid || !_previous.IsValid)
        {
            ShowError("단축키 조합이 올바르지 않습니다.");
            return;
        }
        if (_next.Matches(_previous))
        {
            ShowError("다음 목적지와 이전 목적지에는 다른 키를 지정해 주세요.");
            return;
        }

        _saving = true;
        SaveButton.IsEnabled = false;
        try
        {
            string? error = await _apply(_next.Clone(), _previous.Clone(), DirectKeysCheck.IsChecked == true);
            if (error is null)
            {
                DialogResult = true;
                return;
            }
            ShowError(error);
        }
        finally
        {
            _saving = false;
            SaveButton.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void ClearError()
    {
        ErrorText.Text = "";
        ErrorText.Visibility = Visibility.Collapsed;
    }
}
