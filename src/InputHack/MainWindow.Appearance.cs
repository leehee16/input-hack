using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;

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

    private static readonly Geometry ViewingDurationIcon = Geometry.Parse(
        "M 1,6 C 3.8,1 8.2,1 11,6 C 8.2,11 3.8,11 1,6 Z M 7.5,6 A 1.5,1.5 0 1 0 4.5,6 A 1.5,1.5 0 1 0 7.5,6 Z");
    private static readonly Geometry AwayDurationIcon = Geometry.Parse(
        "M 1,2 V 5 H 4 M 1,5 A 5,5 0 1 1 2,9 M 6,3.5 V 6.5 L 8,7.5");
    private static readonly Geometry TotalDurationIcon = Geometry.Parse(
        "M 2,1 H 10 M 2,11 H 10 M 3,1 V 3 L 6,6 L 3,9 V 11 M 9,1 V 3 L 6,6 L 9,9 V 11");

    private readonly Dictionary<Destination,
        (TextBlock Status, TextBlock Total, Path StatusIcon, TextBlock StatusDetail, TextBlock TotalDetail)> _activityLabels = new();

    private void ApplyDestinationButtonAppearance(Button button)
    {
        if (button.Tag is not Destination destination || !_iconImages.TryGetValue(destination, out Image? image))
            return;
        button.Style = (Style)FindResource("DestinationButtonStyle");
        AutomationProperties.SetName(button, destination.DisplayName);
        Selector.SetIsSelected(button, ReferenceEquals(destination, _active));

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
            Text = string.IsNullOrEmpty(destination.DisplayName)
                ? "?" : System.Globalization.StringInfo.GetNextTextElement(destination.DisplayName),
            Foreground = (Brush)FindResource("AccentBrush"),
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Style = fallbackStyle,
        };
        bool hasNote = !string.IsNullOrWhiteSpace(destination.Note);
        var icon = new Grid { Width = 24, Height = 24 };
        icon.Children.Add(new Border
        {
            Background = (Brush)FindResource("PanelBrush"),
            CornerRadius = new CornerRadius(6),
        });
        icon.Children.Add(fallback);
        icon.Children.Add(image);
        if (hasNote)
        {
            icon.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = (Brush)FindResource("AccentBrush"),
                IsHitTestVisible = false,
            });
        }

        var noteButton = new Button
        {
            Style = (Style)FindResource("ChromeButtonStyle"),
            Padding = new Thickness(3),
            Content = icon,
            ToolTip = hasNote ? "메모 편집" : "메모 추가",
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(noteButton, $"{destination.DisplayName} · {noteButton.ToolTip}");
        noteButton.Click += (_, e) =>
        {
            e.Handled = true;
            EditDestinationNote(destination);
        };
        row.Children.Add(noteButton);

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
        var totalLabel = new TextBlock
        {
            FontSize = 11,
            MinHeight = 15,
            Foreground = (Brush)FindResource("MutedTextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Visibility = Visibility.Hidden,
        };
        var timingRow = new Grid();
        timingRow.ColumnDefinitions.Add(new ColumnDefinition());
        timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        timingRow.ColumnDefinitions.Add(new ColumnDefinition());
        var statusCell = CreateDurationCell(activityLabel, null, out Path statusIcon);
        timingRow.Children.Add(statusCell);
        var totalCell = CreateDurationCell(totalLabel, TotalDurationIcon, out _);
        Grid.SetColumn(totalCell, 2);
        timingRow.Children.Add(totalCell);
        var captions = new StackPanel { Margin = new Thickness(3, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        var heading = new Grid { Height = 18 };
        heading.Children.Add(title);
        if (destination.Note is { } note && hasNote)
        {
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            heading.ColumnDefinitions.Add(new ColumnDefinition());
            Canvas preview = CreateSidebarNotePreview(note);
            Grid.SetColumn(preview, 1);
            heading.Children.Add(preview);
        }
        captions.Children.Add(heading);
        captions.Children.Add(timingRow);
        Grid.SetColumn(captions, 1);
        row.Children.Add(captions);

        Destination? previewSource = destination.GetPreviewSource();
        DependencyProperty statusColor = previewSource is null ? BackgroundProperty : Border.BorderBrushProperty;
        var runningStyle = new Style(typeof(Border));
        runningStyle.Setters.Add(new Setter(statusColor, (Brush)FindResource("InactiveStatusBrush")));
        var running = new DataTrigger
        {
            Binding = new Binding { Source = button, Path = new PropertyPath(DestinationRunningProperty) },
            Value = true,
        };
        running.Setters.Add(new Setter(statusColor, (Brush)FindResource("RunningStatusBrush")));
        runningStyle.Triggers.Add(running);
        var attention = new DataTrigger
        {
            Binding = new Binding { Source = button, Path = new PropertyPath(DestinationAttentionProperty) },
            Value = true,
        };
        attention.Setters.Add(new Setter(statusColor, (Brush)FindResource("AttentionStatusBrush")));
        runningStyle.Triggers.Add(attention);
        Border statusIndicator = previewSource is not null && destination.Preview is { } previewSetting
            ? CreateSidebarWindowPreview(previewSource, previewSetting.Region, runningStyle)
            : new Border
        {
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(5),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 4, 0),
            IsHitTestVisible = false,
            Style = runningStyle,
        };
        Grid.SetColumn(statusIndicator, 2);
        row.Children.Add(statusIndicator);
        var statusDetail = new TextBlock { Visibility = Visibility.Collapsed };
        statusDetail.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(TextBlock.Foreground)) { Source = activityLabel });
        var statusLine = CreateDurationCell(statusDetail, null, out Path detailIcon);
        detailIcon.SetBinding(Path.DataProperty, new Binding(nameof(Path.Data)) { Source = statusIcon });
        statusLine.SetBinding(VisibilityProperty, new Binding(nameof(TextBlock.Visibility)) { Source = statusDetail });
        var totalDetail = new TextBlock { Foreground = totalLabel.Foreground };
        var totalLine = CreateDurationCell(totalDetail, TotalDurationIcon, out _);
        _activityLabels[destination] = (activityLabel, totalLabel, statusIcon, statusDetail, totalDetail);
        button.Content = row;
        button.ToolTip = CreateDestinationToolTip(button, destination, statusLine, totalLine);
        ToolTipService.SetShowDuration(button, int.MaxValue);
    }

    private Canvas CreateSidebarNotePreview(string note)
    {
        var preview = new Canvas { Margin = new Thickness(5, 0, 0, 0), ClipToBounds = true };
        var text = new TextBlock
        {
            Text = note.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' '),
            Foreground = (Brush)FindResource("MutedTextBrush"),
            FontSize = 11,
            TextWrapping = TextWrapping.NoWrap,
            IsHitTestVisible = false,
        };
        Canvas.SetTop(text, 2);
        preview.Children.Add(text);
        preview.SizeChanged += (_, _) =>
        {
            double width = preview.ActualWidth;
            if (width <= 0 || text.DesiredSize.Width <= width)
            {
                preview.OpacityMask = null;
                return;
            }

            var fade = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5),
            };
            fade.GradientStops.Add(new GradientStop(Colors.White, Math.Max(0, 1 - 12 / width)));
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            fade.Freeze();
            preview.OpacityMask = fade;
        };
        return preview;
    }

    private ToolTip CreateDestinationToolTip(Button target, Destination destination,
        FrameworkElement statusLine, FrameworkElement totalLine)
    {
        var detail = new StackPanel();
        detail.Children.Add(new TextBlock
        {
            Text = destination.DisplayName,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        });
        detail.Children.Add(statusLine);
        detail.Children.Add(totalLine);
        detail.Children.Add(new TextBlock
        {
            Text = destination.IsEmpty ? "연결된 내용 없음" : destination.IsWeb ? destination.Url : destination.ExePath,
            Foreground = (Brush)FindResource("MutedTextBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
        });
        if (destination.UsesWebEventAlerts)
            detail.Children.Add(new TextBlock { Text = "웹 이벤트 알림 · 켜짐", Margin = new Thickness(0, 4, 0, 0) });

        return new ToolTip
        {
            Content = detail,
            Placement = PlacementMode.Right,
            PlacementTarget = target,
            HorizontalOffset = 8,
            MaxWidth = 340,
            Padding = new Thickness(10, 8, 10, 8),
            Background = (Brush)FindResource("PanelBrush"),
            BorderBrush = (Brush)FindResource("EdgeBrush"),
            Foreground = Foreground,
            IsHitTestVisible = false,
        };
    }

    private static DockPanel CreateDurationCell(TextBlock label, Geometry? geometry, out Path icon)
    {
        icon = new Path
        {
            Data = geometry,
            Width = 8,
            Height = 8,
            Margin = new Thickness(0, 0, 2, 0),
            Stretch = Stretch.Uniform,
            StrokeThickness = 0.9,
            StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new Binding(nameof(TextBlock.Foreground)) { Source = label });
        icon.SetBinding(VisibilityProperty, new Binding(nameof(TextBlock.Visibility)) { Source = label });
        var cell = new DockPanel();
        cell.Children.Add(icon);
        cell.Children.Add(label);
        return cell;
    }

    private void UpdateDestinationSelection()
    {
        foreach (Button button in _sidebarRows.Values)
        {
            bool selected = ReferenceEquals(button.Tag, _active);
            Selector.SetIsSelected(button, selected);
            UpdateDestinationItemStatus(button);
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
