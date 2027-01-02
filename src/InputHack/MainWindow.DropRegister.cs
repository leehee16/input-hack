using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace InputHack;

public partial class MainWindow
{
    private void SidebarRegistration_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control ||
            e.OriginalSource is TextBoxBase or System.Windows.Controls.PasswordBox ||
            WebDestinationRegistration.FromClipboard() is not { } destination)
            return;

        e.Handled = true;
        RegisterDroppedDestinations(new[] { destination });
    }

    private void SidebarRegistration_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false))
        {
            SetFileRegistrationHint(false);
            if (IsBottomGroupBackground(e))
                TabTarget_DragOver(sender, e);
            return;
        }

        e.Handled = true;
        bool supported = e.Data.GetData(DataFormats.FileDrop) is string[] files
            ? files.Any(IsSupportedRegistrationFile)
            : ReadDroppedWebAddress(e.Data) is not null;
        e.Effects = supported ? e.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
        SetFileRegistrationHint(e.Effects == DragDropEffects.Copy);
    }

    private void SidebarRegistration_DragLeave(object sender, DragEventArgs e) => SetFileRegistrationHint(false);

    private void SidebarRegistration_Drop(object sender, DragEventArgs e)
    {
        SetFileRegistrationHint(false);
        if (e.Data.GetDataPresent(DestinationDragFormat, autoConvert: false))
        {
            if (IsBottomGroupBackground(e))
                SidebarGroup_Drop(BottomGroupDropZone, e);
            return;
        }

        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if ((e.AllowedEffects & DragDropEffects.Copy) == 0)
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            string[] supported = files.Where(IsSupportedRegistrationFile).ToArray();
            Destination[] destinations = supported.Select(ReadRegistrationFile).OfType<Destination>().ToArray();
            if (destinations.Length > 0)
            {
                e.Effects = DragDropEffects.Copy;
                RegisterDroppedDestinations(destinations);
            }
            if (destinations.Length < supported.Length)
                MessageBox.Show(this, "일부 바로가기 또는 실행 파일을 읽을 수 없습니다.",
                    "목적지 등록", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else if (ReadDroppedWebAddress(e.Data) is { } destination)
        {
            e.Effects = DragDropEffects.Copy;
            RegisterDroppedDestinations(new[] { destination });
        }
    }

    private void RegisterDroppedDestinations(IEnumerable<Destination> destinations)
    {
        int duplicates = 0;
        foreach (Destination destination in destinations)
        {
            bool exists = _state.Destinations.Any(saved => destination.IsWeb
                ? saved.IsWeb && string.Equals(WebDestinationRegistration.FromUrl(saved.Url)?.Url, destination.Url,
                    StringComparison.Ordinal)
                : !saved.IsWeb && !saved.IsEmpty &&
                    string.Equals(saved.ExePath, destination.ExePath, StringComparison.OrdinalIgnoreCase));
            if (exists)
                duplicates++;
            else
                AddDestination(destination);
        }
        if (duplicates > 0)
            MessageBox.Show(this, "이미 등록된 목적지가 있습니다.", "목적지 등록", MessageBoxButton.OK,
                MessageBoxImage.Information);
    }

    private static Destination? ReadDroppedWebAddress(IDataObject data)
    {
        try
        {
            return WebDestinationRegistration.FromUrl(data.GetData(DataFormats.UnicodeText) as string)
                ?? WebDestinationRegistration.FromUrl(data.GetData(DataFormats.Text) as string);
        }
        catch (ExternalException)
        {
            return null;
        }
    }

    private static bool IsSupportedRegistrationFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk" or ".url";

    private static Destination? ReadRegistrationFile(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".exe" => CreateExternalRegistration(path),
                ".lnk" => ReadWindowsShortcut(path),
                ".url" => ReadInternetShortcut(path),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException)
        {
            return null;
        }
    }

    private static Destination? ReadInternetShortcut(string path)
    {
        bool internetShortcut = false;
        foreach (string rawLine in File.ReadLines(path))
        {
            string line = rawLine.Trim();
            if (line.StartsWith('['))
                internetShortcut = line.Equals("[InternetShortcut]", StringComparison.OrdinalIgnoreCase);
            if (internetShortcut && line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                return WebDestinationRegistration.FromUrl(line[4..]);
        }
        return null;
    }

    private static Destination? ReadWindowsShortcut(string path)
    {
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null || Activator.CreateInstance(shellType) is not { } shell)
            return null;

        object? shortcut = null;
        try
        {
            shortcut = ((dynamic)shell).CreateShortcut(path);
            string exePath = Environment.ExpandEnvironmentVariables((string)((dynamic)shortcut).TargetPath);
            if (!Path.IsPathFullyQualified(exePath) || !File.Exists(exePath) ||
                !string.Equals(Path.GetExtension(exePath), ".exe", StringComparison.OrdinalIgnoreCase))
                return null;

            Destination destination = CreateExternalRegistration(exePath);
            destination.Name = Path.GetFileNameWithoutExtension(path);
            destination.Arguments = (string)((dynamic)shortcut).Arguments;
            destination.WorkingDirectory = Environment.ExpandEnvironmentVariables((string)((dynamic)shortcut).WorkingDirectory);
            return destination;
        }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut))
                Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
        }
    }

    private static Destination CreateExternalRegistration(string path) => new()
    {
        Kind = "app",
        Name = Path.GetFileNameWithoutExtension(path),
        ExePath = path,
    };
}
