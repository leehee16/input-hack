using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace InputHack;

public partial class MainWindow : Window
{
    private static readonly string StatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "InputHack", "destinations.json");

    private SavedState _state = new();
    private readonly DispatcherTimer _pollTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public MainWindow()
    {
        InitializeComponent();
        LoadState();
        Left = _state.Left;
        Top = _state.Top;
        Width = _state.Width;
        Height = _state.Height;
        RebuildIcons();
        _pollTimer.Tick += (_, _) => RefreshRunningStates();
        _pollTimer.Start();
        Closing += (_, _) => SaveState();
    }

    private IntPtr OwnHandle => new WindowInteropHelper(this).Handle;

    // ---------- 아이콘 줄 ----------

    private void RebuildIcons()
    {
        IconStack.Children.Clear();
        foreach (Destination destination in _state.Destinations)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var image = new Image
            {
                Width = 36,
                Height = 36,
                Source = WindowFinder.GetExeIcon(destination.ExePath),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var label = new TextBlock
            {
                Text = destination.Name,
                Foreground = Brushes.White,
                FontSize = 11,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            panel.Children.Add(image);
            panel.Children.Add(label);

            var button = new Button
            {
                Content = panel,
                Tag = destination,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ToolTip = $"{destination.Name}\n{destination.ExePath}\n오른쪽 클릭: 등록 해제",
                Cursor = Cursors.Hand,
            };
            button.Click += async (_, _) => await ActivateAsync(destination);
            button.MouseRightButtonUp += (_, _) => RemoveDestination(destination);
            IconStack.Children.Add(button);
        }
        RefreshRunningStates();
    }

    /// <summary>켜져 있지 않은 목적지 아이콘을 흐리게 표시한다.</summary>
    private void RefreshRunningStates()
    {
        foreach (object child in IconStack.Children)
        {
            if (child is Button button && button.Tag is Destination destination)
                button.Opacity = WindowFinder.IsRunning(destination, OwnHandle) ? 1.0 : 0.35;
        }
    }

    // ---------- 목적지 켜기 / 액자에 넣기 ----------

    private async Task ActivateAsync(Destination destination)
    {
        OpenWindow? window = WindowFinder.FindDestination(destination, OwnHandle);
        if (window is null)
        {
            if (!File.Exists(destination.ExePath))
            {
                MessageBox.Show(this, $"실행 파일을 찾을 수 없습니다.\n{destination.ExePath}",
                    "입력창 해킹", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Process.Start(new ProcessStartInfo(destination.ExePath, destination.Arguments)
            {
                UseShellExecute = true,
            });
            // 창이 뜰 때까지 최대 10초 기다린다.
            for (int i = 0; i < 50 && window is null; i++)
            {
                await Task.Delay(200);
                window = WindowFinder.FindDestination(destination, OwnHandle);
            }
        }
        if (window is null)
        {
            MessageBox.Show(this, "창이 뜨는 것을 확인하지 못했습니다. 다시 눌러 보세요.",
                "입력창 해킹", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        WindowFinder.MoveIntoFrame(window.Handle, FrameRectPhysical());
        RefreshRunningStates();
    }

    /// <summary>액자 영역의 화면 좌표(물리 픽셀).</summary>
    private Rect FrameRectPhysical()
    {
        Point topLeftDip = FrameBorder.TranslatePoint(new Point(0, 0), this);
        var dpi = VisualTreeHelper.GetDpi(this);
        double x = (Left + topLeftDip.X) * dpi.DpiScaleX;
        double y = (Top + topLeftDip.Y) * dpi.DpiScaleY;
        double width = FrameBorder.ActualWidth * dpi.DpiScaleX;
        double height = FrameBorder.ActualHeight * dpi.DpiScaleY;
        return new Rect(x, y, width, height);
    }

    // ---------- 등록 / 해제 ----------

    private void Register_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new RegisterWindow(OwnHandle) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is not null)
        {
            _state.Destinations.Add(dialog.Result);
            SaveState();
            RebuildIcons();
        }
    }

    private void RemoveDestination(Destination destination)
    {
        MessageBoxResult answer = MessageBox.Show(this,
            $"'{destination.Name}' 등록을 해제할까요?",
            "입력창 해킹", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK)
            return;
        _state.Destinations.Remove(destination);
        SaveState();
        RebuildIcons();
    }

    // ---------- 창 조작 / 저장 ----------

    private void Strip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void LoadState()
    {
        try
        {
            if (File.Exists(StatePath))
            {
                string json = File.ReadAllText(StatePath);
                _state = JsonSerializer.Deserialize<SavedState>(json) ?? new SavedState();
                // 옛 저장 파일: 이름이 실행 파일 이름이면 창 제목으로 바꾸고 핵심 부분을 채운다.
                foreach (Destination d in _state.Destinations)
                {
                    if (d.TitleKey.Length == 0)
                        d.TitleKey = WindowFinder.ExtractTitleKey(d.WindowTitle);
                    if (d.WindowTitle.Length > 0 &&
                        string.Equals(d.Name, Path.GetFileNameWithoutExtension(d.ExePath),
                            StringComparison.OrdinalIgnoreCase))
                        d.Name = d.WindowTitle;
                }
            }
        }
        catch
        {
            _state = new SavedState();
        }
    }

    private void SaveState()
    {
        _state.Left = Left;
        _state.Top = Top;
        _state.Width = Width;
        _state.Height = Height;
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        string json = JsonSerializer.Serialize(_state,
            new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(StatePath, json);
    }
}
