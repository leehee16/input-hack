using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private void EditDestinationNote(Destination destination)
    {
        if (_closed || !_state.Destinations.Contains(destination))
            return;

        var input = CreateNoteTextBox(destination.Note ?? "", isReadOnly: false);
        var dialog = CreateNoteWindow($"메모 · {destination.DisplayName}", 430, 280);
        var panel = new DockPanel { Margin = new Thickness(14) };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0),
        };
        DockPanel.SetDock(actions, Dock.Bottom);
        var style = (Style)FindResource("ChromeButtonStyle");
        actions.Children.Add(new Button { Content = "취소", IsCancel = true, Style = style });
        var save = new Button
        {
            Content = "저장",
            ToolTip = "Enter로 저장 · Shift+Enter로 줄바꿈",
            Style = style,
            Background = (Brush)FindResource("AccentSurfaceBrush"),
            Foreground = Foreground,
        };
        actions.Children.Add(save);
        panel.Children.Add(actions);
        panel.Children.Add(input);
        dialog.Content = panel;

        void SaveNote()
        {
            if (TrySaveNote(destination, input.Text, dialog))
                dialog.DialogResult = true;
        }

        save.Click += (_, _) => SaveNote();
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyboardDevice.Modifiers != ModifierKeys.None)
                return;

            e.Handled = true;
            SaveNote();
        };
        dialog.Loaded += (_, _) => input.Focus();

        if (dialog.ShowDialog() == true)
            RebuildIcons();
        else
            RefreshRunningStates();
    }

    private bool TrySaveNote(Destination destination, string text, Window owner)
    {
        if (_stateLoadFailed)
        {
            MessageBox.Show(owner, "설정 파일을 불러오지 못해 이번 실행에서는 메모를 저장할 수 없습니다.",
                "메모 저장", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        string? previous = destination.Note;
        if (!_state.UpdateNote(destination, text, DateTimeOffset.UtcNow))
            return true;

        try
        {
            SaveState();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            destination.Note = previous;
            _state.NoteLog.RemoveAt(_state.NoteLog.Count - 1);
            MessageBox.Show(owner, $"메모를 저장하지 못했습니다.\n{ex.Message}", "메모 저장",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private void NoteLog_Click(object sender, RoutedEventArgs e)
    {
        SettingsButton.ContextMenu.IsOpen = false;
        var dialog = CreateNoteWindow("메모 기록", 590, 420);
        if (_state.NoteLog.Count == 0)
        {
            dialog.Content = new TextBlock
            {
                Text = "저장된 메모 기록이 없습니다.",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        else
        {
            var panel = new DockPanel { Margin = new Thickness(14) };
            var entries = new ListBox
            {
                Background = (Brush)FindResource("PanelBrush"),
                Foreground = Foreground,
                BorderBrush = (Brush)FindResource("EdgeBrush"),
                MaxHeight = 154,
                Margin = new Thickness(0, 0, 0, 8),
            };
            AutomationProperties.SetName(entries, "저장 시각과 탭");
            NoteEntry[] history = _state.NoteLog.AsEnumerable().Reverse().ToArray();
            entries.ItemsSource = history.Select(entry =>
                $"{entry.ChangedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}   {entry.DestinationName}");

            var text = CreateNoteTextBox("", isReadOnly: true);
            entries.SelectionChanged += (_, _) =>
            {
                if (entries.SelectedIndex >= 0)
                    text.Text = history[entries.SelectedIndex].Text ?? "메모를 지웠습니다.";
            };
            entries.SelectedIndex = 0;
            DockPanel.SetDock(entries, Dock.Top);
            panel.Children.Add(entries);
            panel.Children.Add(text);
            dialog.Content = panel;
        }
        dialog.ShowDialog();
        RefreshRunningStates();
    }

    private TextBox CreateNoteTextBox(string text, bool isReadOnly)
    {
        var input = new TextBox
        {
            Text = text,
            AcceptsReturn = true,
            IsReadOnly = isReadOnly,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(8),
            Background = (Brush)FindResource("AccentSurfaceBrush"),
            Foreground = Foreground,
            CaretBrush = Foreground,
            BorderBrush = (Brush)FindResource("EdgeBrush"),
        };
        AutomationProperties.SetName(input, "메모 내용");
        return input;
    }

    private Window CreateNoteWindow(string title, double width, double height) => new()
    {
        Owner = this,
        Title = title,
        Width = width,
        Height = height,
        ResizeMode = ResizeMode.NoResize,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Background = (Brush)FindResource("PanelBrush"),
        Foreground = Foreground,
        ShowInTaskbar = false,
    };
}
