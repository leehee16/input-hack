using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace InputHack;

public partial class RegisterWindow : Window
{
    private readonly Func<IReadOnlyList<OpenWindow>> _listOpenWindows;
    private readonly Destination? _reconnecting;

    public Destination? Result { get; private set; }
    public OpenWindow? SelectedWindow { get; private set; }

    internal RegisterWindow(Func<IReadOnlyList<OpenWindow>> listOpenWindows, Destination? reconnecting = null)
    {
        InitializeComponent();
        _listOpenWindows = listOpenWindows;
        _reconnecting = reconnecting;
        if (reconnecting is not null)
        {
            Title = $"창 다시 연결 · {reconnecting.DisplayName}";
            WebRegistration.Visibility = Visibility.Collapsed;
            BrowseExeButton.Visibility = Visibility.Collapsed;
            WindowListTitle.Text = "연결할 창";
            WindowListHint.Text = "창을 눌러 연결";
        }
        else
        {
            UrlBox.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter)
                    return;
                e.Handled = true;
                RegisterUrl();
            };
            if (WebDestinationRegistration.FromClipboard() is { } copied)
            {
                UrlBox.Text = copied.Url;
                Loaded += (_, _) =>
                {
                    UrlBox.Focus();
                    UrlBox.SelectAll();
                };
            }
        }
        Refresh();
    }

    private void Refresh()
    {
        IReadOnlyList<OpenWindow> windows = _listOpenWindows();
        var icons = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<WindowListRow>();
        foreach (OpenWindow window in windows)
        {
            if (!icons.TryGetValue(window.ExePath, out ImageSource? icon))
            {
                icon = WindowFinder.GetExeIcon(window.ExePath);
                icons.Add(window.ExePath, icon);
            }
            rows.Add(new WindowListRow(window, icon));
        }
        WindowList.ItemsSource = rows;
        EmptyWindowList.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

    private void WindowList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(WindowList, source) is ListBoxItem { Content: WindowListRow row })
        {
            e.Handled = true;
            SelectWindow(row.Window);
        }
    }

    private void WindowList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || WindowList.SelectedItem is not WindowListRow row)
            return;
        e.Handled = true;
        SelectWindow(row.Window);
    }

    private void SelectWindow(OpenWindow chosen)
    {
        SelectedWindow = chosen;
        if (_reconnecting is null)
        {
            Result = new Destination
            {
                Kind = "app",
                Name = chosen.Title,
                WindowTitle = chosen.Title,
                TitleKey = chosen.Title,
                ExePath = chosen.ExePath,
            };
        }
        DialogResult = true;
    }

    private sealed record WindowListRow(OpenWindow Window, ImageSource? Icon)
    {
        public string Title => Window.Title;
        public string ProcessName => Path.GetFileName(Window.ExePath);
    }

    private void RegisterUrl_Click(object sender, RoutedEventArgs e) => RegisterUrl();

    private void RegisterUrl()
    {
        string text = UrlBox.Text.Trim();
        if (text.Length == 0)
            return;
        if (!text.Contains("://"))
            text = "https://" + text;
        if (WebDestinationRegistration.FromUrl(text) is not { } destination)
        {
            MessageBox.Show(this, "주소를 확인해 주세요. 예: https://claude.ai",
                "목적지 등록", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Result = destination;
        DialogResult = true;
    }

    private void BrowseExe_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "실행 파일 고르기",
            Filter = "실행 파일 (*.exe)|*.exe|모든 파일 (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true)
            return;
        Result = new Destination
        {
            Kind = "app",
            Name = Path.GetFileNameWithoutExtension(dialog.FileName),
            WindowTitle = "",
            ExePath = dialog.FileName,
        };
        DialogResult = true;
    }
}
