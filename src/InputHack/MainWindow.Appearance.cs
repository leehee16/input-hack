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

    private void ApplyDestinationButtonAppearance(Button button)
    {
        if (button.Tag is not Destination destination || !_iconImages.TryGetValue(destination, out Image? image))
            return;
        button.Style = (Style)FindResource("DestinationButtonStyle");
        AutomationProperties.SetName(button, destination.Name);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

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
            Text = string.IsNullOrEmpty(destination.Name)
                ? "?"
                : System.Globalization.StringInfo.GetNextTextElement(destination.Name),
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
            Text = destination.Name,
            Foreground = Foreground,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 4, 0),
        };
        Grid.SetColumn(title, 1);
        row.Children.Add(title);

        var runningStyle = new Style(typeof(Border));
        runningStyle.Setters.Add(new Setter(BackgroundProperty, (Brush)FindResource("InactiveStatusBrush")));
        var running = new DataTrigger
        {
            Binding = new Binding { Source = button, Path = new PropertyPath(DestinationRunningProperty) },
            Value = true,
        };
        running.Setters.Add(new Setter(BackgroundProperty, (Brush)FindResource("AccentBrush")));
        runningStyle.Triggers.Add(running);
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

    private static void SetDestinationRunningState(Button button, bool running)
    {
        button.SetValue(DestinationRunningProperty, running);
        UpdateDestinationItemStatus(button);
    }

    private static void UpdateDestinationItemStatus(Button button)
    {
        bool running = (bool)button.GetValue(DestinationRunningProperty);
        string status = Selector.GetIsSelected(button) ? "현재 목적지" : running ? "실행 중" : "꺼짐";
        AutomationProperties.SetItemStatus(button, status);
    }

    private void ApplyTopmostButtonAppearance()
    {
        TopmostButton.Content = Topmost ? "고정 켜짐" : "고정 꺼짐";
        TopmostButton.Background = Topmost ? (Brush)FindResource("AccentSurfaceBrush") : Brushes.Transparent;
        TopmostButton.Foreground = (Brush)FindResource(Topmost ? "AccentBrush" : "MutedTextBrush");
        TopmostButton.ToolTip = Topmost ? "항상 위에 표시 끄기" : "항상 위에 표시 켜기";
        AutomationProperties.SetName(TopmostButton, (string)TopmostButton.ToolTip);
    }
}
