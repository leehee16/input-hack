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

    /// <summary>
    /// 지금 마우스 포인터가 실제로 올려진 사이드바 항목인지. WPF의 <c>IsMouseOver</c>는 목록이 재배치·스크롤돼
    /// 마우스 아래에서 벗어난 항목에 true로 남을 수 있어(#46), 목록을 다시 배치한 뒤 포인터 위치를 다시
    /// 조사한 값을 이 속성에 넣고 템플릿(hover 배경)은 이 속성만 본다.
    /// </summary>
    public static readonly DependencyProperty DestinationHoverProperty =
        DependencyProperty.RegisterAttached("DestinationHover", typeof(bool), typeof(MainWindow),
            new PropertyMetadata(false));

    public static bool GetDestinationHover(DependencyObject element) =>
        (bool)element.GetValue(DestinationHoverProperty);

    public static void SetDestinationHover(DependencyObject element, bool value) =>
        element.SetValue(DestinationHoverProperty, value);

    private readonly Dictionary<Destination, TextBlock> _keyLabels = new();
    private readonly Dictionary<Destination, TextBlock> _activityLabels = new();

    private void ApplyDestinationButtonAppearance(Button button)
    {
        if (button.Tag is not Destination destination || !_iconImages.TryGetValue(destination, out Image? image))
            return;
        button.Style = (Style)FindResource("DestinationButtonStyle");
        AutomationProperties.SetName(button, destination.DisplayName);

        // 버튼을 만드는 순간부터 거리 기준 기본 배율·불투명도를 붙여, 첫 프레임에 스케일 1.0인
        // 평평한 리스트가 번쩍이지 않게 한다. 정확한 거리 값은 같은 동기 패스에서 뒤이어
        // ApplyWheelLayout이 다시 계산해 확정한다.
        SidebarWheelLayout.WheelLook initialLook = SidebarWheelLayout.LookForDistance(
            ReferenceEquals(destination, _active) ? 0 : 1);
        button.LayoutTransform = new ScaleTransform(initialLook.Scale, initialLook.Scale);
        button.Opacity = initialLook.Opacity;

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
            Text = string.IsNullOrEmpty(destination.DisplayName)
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
        // 현재 탭이 접힌 제외 그룹에 들어가면 그 그룹을 펼쳐서 보이게 한다.
        if (_active is { InTabGroup: false } && _excludedCollapsed)
            _excludedCollapsed = false;

        foreach (Button button in IconStack.Children.OfType<Button>())
        {
            bool selected = ReferenceEquals(button.Tag, _active);
            Selector.SetIsSelected(button, selected);
            UpdateDestinationItemStatus(button);
        }

        // BringIntoView 대신 현재 탭을 스크롤 뷰포트 세로 기준점(아래쪽 72%)에 맞추고,
        // 중심에서의 거리에 따라 목록을 단계적으로 축소한다.
        ArrangeSidebarChildren();
        SyncRunningLabelsToDisplay();
        ApplyWheelLayout(centerActive: true);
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
