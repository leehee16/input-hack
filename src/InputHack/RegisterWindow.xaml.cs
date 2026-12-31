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
            Name = chosen.Title,
            WindowTitle = chosen.Title,
            TitleKey = WindowFinder.ExtractTitleKey(chosen.Title),
            ExePath = chosen.ExePath,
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
            Name = Path.GetFileNameWithoutExtension(dialog.FileName),
            WindowTitle = "",
            ExePath = dialog.FileName,
        };
        DialogResult = true;
    }
}
