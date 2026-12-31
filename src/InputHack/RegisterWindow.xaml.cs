using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace InputHack;

public partial class RegisterWindow : Window
{
    private readonly IntPtr _excludeHandle;
    private List<OpenWindow> _windows = new();

    public Destination? Result { get; private set; }

    public RegisterWindow(IntPtr excludeHandle)
    {
        InitializeComponent();
        _excludeHandle = excludeHandle;
        Refresh();
    }

    private void Refresh()
    {
        _windows = WindowFinder.ListOpenWindows(_excludeHandle);
        WindowList.ItemsSource = _windows
            .Select(w => $"{w.Title}\n{Path.GetFileName(w.ExePath)}")
            .ToList();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

    private void WindowList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        int index = WindowList.SelectedIndex;
        if (index < 0 || index >= _windows.Count)
            return;
        OpenWindow chosen = _windows[index];
        Result = new Destination
        {
            Kind = "app",
            Name = chosen.Title,
            WindowTitle = chosen.Title,
            TitleKey = WindowFinder.ExtractTitleKey(chosen.Title),
            ExePath = chosen.ExePath,
        };
        DialogResult = true;
    }

    private void RegisterUrl_Click(object sender, RoutedEventArgs e)
    {
        string text = UrlBox.Text.Trim();
        if (text.Length == 0)
            return;
        if (!text.Contains("://"))
            text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            MessageBox.Show(this, "주소를 확인해 주세요. 예: https://claude.ai",
                "목적지 등록", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Result = new Destination
        {
            Kind = "web",
            Name = uri.Host,
            Url = uri.ToString(),
        };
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
