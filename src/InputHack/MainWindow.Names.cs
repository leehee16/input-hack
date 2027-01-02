using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private void RenameDestination(Destination destination)
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        var input = new TextBox
        {
            Text = destination.DisplayName,
            Padding = new Thickness(8, 5, 8, 5),
            Background = (Brush)FindResource("AccentSurfaceBrush"),
            Foreground = Foreground,
            CaretBrush = Foreground,
            BorderBrush = (Brush)FindResource("EdgeBrush"),
        };
        AutomationProperties.SetName(input, "탭 이름");
        panel.Children.Add(input);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0),
        };
        var style = (Style)FindResource("ChromeButtonStyle");
        var cancel = new Button { Content = "취소", IsCancel = true, Style = style };
        var save = new Button
        {
            Content = "저장",
            IsDefault = true,
            Style = style,
            Background = (Brush)FindResource("AccentSurfaceBrush"),
            Foreground = Foreground,
            Margin = new Thickness(6, 0, 0, 0),
            IsEnabled = !string.IsNullOrWhiteSpace(input.Text),
        };
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        panel.Children.Add(actions);

        var dialog = new Window
        {
            Owner = this,
            Title = "탭 이름 바꾸기",
            Width = 360,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("PanelBrush"),
            Foreground = Foreground,
            ShowInTaskbar = false,
            Content = panel,
        };
        input.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        save.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };

        if (dialog.ShowDialog() == true)
            SetDestinationName(destination, input.Text);
    }

    private void SetDestinationName(Destination destination, string? customName)
    {
        string? name = customName?.Trim();
        destination.CustomName = string.IsNullOrEmpty(name) || name == (destination.TabName ?? destination.Name)
            ? null : name;
        if (_active == destination && !destination.IsWeb && !destination.IsEmpty)
            FramePlaceholder.Text = destination.DisplayName;
        SaveState();
        RebuildIcons();
    }
}
