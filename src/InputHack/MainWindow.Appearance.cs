using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace InputHack;

public partial class MainWindow
{
    private static readonly DependencyProperty DestinationRunningProperty =
        DependencyProperty.RegisterAttached("DestinationRunning", typeof(bool), typeof(MainWindow),
            new PropertyMetadata(false));
    private static readonly DependencyProperty DestinationAttentionProperty =
        DependencyProperty.RegisterAttached("DestinationAttention", typeof(bool), typeof(MainWindow),
            new PropertyMetadata(false));
    private readonly Dictionary<Destination, TextBlock> _keyLabels = new();
    private readonly Dictionary<Destination, TextBlock> _activityLabels = new();

    private void ApplyDestinationButtonAppearance(Button button)
    {
        if (button.Tag is not Destination destination || !_iconImages.TryGetValue(destination, out Image? image))
            return;
        button.Style = (Style)FindResource("DestinationButtonStyle");
        AutomationProperties.SetName(button, destination.DisplayName);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(13) });

        image.Width = 24;
        image.Height = 24;
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var fallbackStyle = new Style(typeof(TextBlock));
        fallbackStyle.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
        var emptySource = new DataTrigger
        {
            Binding = new Binding(nameof(Image.Source)) { Source = image },
            Value = null,
        };
        emptySource.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible));
        fallbackStyle.Triggers.Add(emptySource);
        var fallback = new TextBlock
        {
            Text = destination.IsLayout ? "▦" : string.IsNullOrEmpty(destination.DisplayName)
                ? "?" : System.Globalization.StringInfo.GetNextTextElement(destination.DisplayName),
            Foreground = (Brush)FindResource("AccentBrush"),
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Style = fallbackStyle,
        };
        var icon = new Grid();
        icon.Children.Add(new Border
        {
            Background = (Brush)FindResource("PanelBrush"),
            CornerRadius = new CornerRadius(6),
        });
        icon.Children.Add(fallback);
        icon.Children.Add(image);
        row.Children.Add(icon);

        var title = new TextBlock
        {
            Text = destination.DisplayName,
            Foreground = Foreground,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var activityLabel = new TextBlock
        {
            FontSize = 11,
            MinHeight = 15,
            Foreground = (Brush)FindResource("MutedTextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Visibility = Visibility.Hidden,
        };
        var captions = new StackPanel { Margin = new Thickness(7, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        captions.Children.Add(title);
        captions.Children.Add(activityLabel);
        Grid.SetColumn(captions, 1);
        row.Children.Add(captions);

        var runningStyle = new Style(typeof(Border));
        runningStyle.Setters.Add(new Setter(BackgroundProperty, (Brush)FindResource("InactiveStatusBrush")));
        var running = new DataTrigger
        {
            Binding = new Binding { Source = button, Path = new PropertyPath(DestinationRunningProperty) },
            Value = true,
        };
        running.Setters.Add(new Setter(BackgroundProperty, (Brush)FindResource("RunningStatusBrush")));
        runningStyle.Triggers.Add(running);
        var attention = new DataTrigger
        {
            Binding = new Binding { Source = button, Path = new PropertyPath(DestinationAttentionProperty) },
            Value = true,
        };
        attention.Setters.Add(new Setter(BackgroundProperty, (Brush)FindResource("AttentionStatusBrush")));
        runningStyle.Triggers.Add(attention);
        var runningDot = new Border
        {
            Width = 5,
            Height = 5,
            CornerRadius = new CornerRadius(3),
            VerticalAlignment = VerticalAlignment.Center,
            Style = runningStyle,
        };
        Grid.SetColumn(runningDot, 2);
        row.Children.Add(runningDot);
        var keyLabel = new TextBlock
        {
            FontSize = 10,
            Foreground = (Brush)FindResource("AccentBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right,
        };
        Grid.SetColumn(keyLabel, 3);
        row.Children.Add(keyLabel);
        _keyLabels[destination] = keyLabel;
        _activityLabels[destination] = activityLabel;
        button.Content = row;
    }

    private void UpdateDestinationSelection()
    {
        foreach (Button button in IconStack.Children.OfType<Button>())
        {
            bool selected = ReferenceEquals(button.Tag, _active);
            bool changed = Selector.GetIsSelected(button) != selected;
            Selector.SetIsSelected(button, selected);
            UpdateDestinationItemStatus(button);
            if (selected && changed)
                button.BringIntoView();
        }
    }

    private static void SetDestinationStatus(Button button, bool running, bool attention)
    {
        button.SetValue(DestinationRunningProperty, running);
        button.SetValue(DestinationAttentionProperty, running && attention);
        UpdateDestinationItemStatus(button);
    }

    private static void UpdateDestinationItemStatus(Button button)
    {
        bool running = (bool)button.GetValue(DestinationRunningProperty);
        bool attention = (bool)button.GetValue(DestinationAttentionProperty);
        string status = attention ? "확인할 알림" : Selector.GetIsSelected(button) ? "현재 목적지" : running ? "실행 중" : "꺼짐";
        AutomationProperties.SetItemStatus(button, status);
    }

    private void ApplyTopmostButtonAppearance()
    {
        TopmostButton.Content = Topmost ? "고정 켜짐" : "고정 꺼짐";
        ApplyToggleColors(TopmostButton, Topmost);
        TopmostButton.ToolTip = Topmost ? "항상 위에 표시 끄기" : "항상 위에 표시 켜기";
        AutomationProperties.SetName(TopmostButton, (string)TopmostButton.ToolTip);
    }

    private void ApplyToggleColors(Button button, bool enabled)
    {
        button.Background = enabled ? (Brush)FindResource("EnabledSurfaceBrush") : Brushes.Transparent;
        button.Foreground = (Brush)FindResource(enabled ? "RunningStatusBrush" : "MutedTextBrush");
    }
}
