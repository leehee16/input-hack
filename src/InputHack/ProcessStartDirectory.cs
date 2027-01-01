using System.IO;

namespace InputHack;

/// <summary>
/// 자식 프로세스가 물려받을 작업 디렉터리 계산.
/// 탭윈도우가 설치 폴더(%LOCALAPPDATA%\TabWindow\current)를 작업 디렉터리로 물려받은 채 실행되면
/// Process.Start·WebView2 자식 프로세스가 그 폴더 핸들을 잡고 있어 Velopack 업데이트가 설치 폴더를
/// 바꾸지 못한다("다른 프로세스가 파일을 사용 중"). 그래서 작업 디렉터리를 설치 폴더 밖으로 옮긴다.
/// WPF에 의존하지 않는 순수 함수 모음이라 단위 테스트로 검증한다.
/// </summary>
public static class ProcessStartDirectory
{
    /// <summary>Velopack이 설치하는 폴더 이름(%LOCALAPPDATA%\TabWindow).</summary>
    public const string InstallFolderName = "TabWindow";

    /// <summary><paramref name="directory"/>가 <c>%LOCALAPPDATA%\TabWindow</c>와 같거나 그 하위인지.</summary>
    public static bool IsInsideInstallFolder(string? directory, string? localAppData)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(localAppData))
            return false;
        try
        {
            string installRoot = TrimEnd(Path.GetFullPath(Path.Combine(localAppData, InstallFolderName)));
            string full = TrimEnd(Path.GetFullPath(directory));
            if (string.Equals(full, installRoot, StringComparison.OrdinalIgnoreCase))
                return true;
            return full.StartsWith(installRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                   full.StartsWith(installRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or
            PathTooLongException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>
    /// 앱 시작 시 작업 디렉터리. 설치 폴더 안을 가리키고 있으면 사용자 폴더(없으면 시스템 폴더)로 바꾸고,
    /// 이미 설치 폴더 밖이면 그대로 둔다.
    /// </summary>
    public static string ResolveStartupDirectory(string? currentDirectory, string? localAppData,
        string? userProfile, string? systemDirectory)
    {
        if (!string.IsNullOrWhiteSpace(currentDirectory) && !IsInsideInstallFolder(currentDirectory, localAppData))
            return currentDirectory;
        return Fallback(userProfile, systemDirectory);
    }

    /// <summary>
    /// 외부 앱을 실행할 때 줄 작업 디렉터리. 실행 파일의 부모 폴더를 쓰고,
    /// 경로가 비어 있거나 설치 폴더 안이면 사용자 폴더(없으면 시스템 폴더)로 폴백한다.
    /// </summary>
    public static string ResolveWorkingDirectory(string? exePath, string? localAppData,
        string? userProfile, string? systemDirectory)
    {
        string? directory = null;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            try
            {
                directory = Path.GetDirectoryName(Path.GetFullPath(exePath));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or
                PathTooLongException or System.Security.SecurityException)
            {
                directory = null;
            }
        }
        if (string.IsNullOrWhiteSpace(directory) || IsInsideInstallFolder(directory, localAppData))
            return Fallback(userProfile, systemDirectory);
        return directory;
    }

    /// <summary>사용자 폴더, 없으면 시스템 폴더. 둘 다 비어 있으면 빈 문자열.</summary>
    public static string Fallback(string? userProfile, string? systemDirectory)
    {
        if (!string.IsNullOrWhiteSpace(userProfile))
            return userProfile;
        if (!string.IsNullOrWhiteSpace(systemDirectory))
            return systemDirectory;
        return "";
    }

    // ----- 실행 환경 값으로 바로 계산하는 편의 함수 -----

    /// <summary>지금 프로세스의 작업 디렉터리를 옮길 값. 옮길 필요가 없으면 null.</summary>
    public static string? SafeStartupWorkingDirectory()
    {
        string current = Environment.CurrentDirectory;
        string resolved = ResolveStartupDirectory(
            current,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.SystemDirectory);
        if (resolved.Length == 0 || string.Equals(resolved, current, StringComparison.OrdinalIgnoreCase))
            return null;
        return resolved;
    }

    /// <summary>실행 파일에 줄 작업 디렉터리(실행 환경 값 사용).</summary>
    public static string WorkingDirectoryFor(string? exePath, string? shortcutDirectory = null)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(shortcutDirectory) && Path.IsPathFullyQualified(shortcutDirectory) &&
            Directory.Exists(shortcutDirectory) && !IsInsideInstallFolder(shortcutDirectory, localAppData))
            return shortcutDirectory;
        return ResolveWorkingDirectory(
            exePath, localAppData,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.SystemDirectory);
    }

    /// <summary>사용자 폴더(없으면 시스템 폴더). 실행 파일 경로가 없는 실행(URL 열기 등)이나 업데이트 재시작에 쓴다.</summary>
    public static string FallbackWorkingDirectory() =>
        Fallback(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.SystemDirectory);

    private static string TrimEnd(string path) =>
        path.Length <= 1 ? path : path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
