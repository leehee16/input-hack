using System.IO;
using InputHack;
using Xunit;

namespace InputHack.Tests;

public sealed class ProcessStartDirectoryTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "inputhack-tests");
    private static readonly string LocalAppData = Path.Combine(Root, "LocalAppData");
    private static readonly string UserProfile = Path.Combine(Root, "User");
    private static readonly string SystemDirectory = Path.Combine(Root, "Windows", "System32");

    [Fact]
    public void IsInsideInstallFolder_MatchesInstallRootAndChildren()
    {
        string installRoot = Path.Combine(LocalAppData, "TabWindow");
        Assert.True(ProcessStartDirectory.IsInsideInstallFolder(installRoot, LocalAppData));
        Assert.True(ProcessStartDirectory.IsInsideInstallFolder(
            Path.Combine(installRoot, "current"), LocalAppData));
        Assert.True(ProcessStartDirectory.IsInsideInstallFolder(
            Path.Combine(installRoot, "current", "nested", "dir"), LocalAppData));
        Assert.True(ProcessStartDirectory.IsInsideInstallFolder(
            Path.Combine(installRoot, "current").ToUpperInvariant(), LocalAppData));

        // 이름이 비슷한 옆 폴더나 무관한 폴더는 설치 폴더 밖이다.
        Assert.False(ProcessStartDirectory.IsInsideInstallFolder(
            Path.Combine(LocalAppData, "TabWindow2", "current"), LocalAppData));
        Assert.False(ProcessStartDirectory.IsInsideInstallFolder(Path.Combine(Root, "Projects"), LocalAppData));
        Assert.False(ProcessStartDirectory.IsInsideInstallFolder("", LocalAppData));
        Assert.False(ProcessStartDirectory.IsInsideInstallFolder(null, LocalAppData));
        Assert.False(ProcessStartDirectory.IsInsideInstallFolder(Path.Combine(Root, "Projects"), null));
    }

    [Fact]
    public void ResolveWorkingDirectory_UsesParentFolderOfExecutable()
    {
        string exe = Path.Combine(Root, "Apps", "chrome.exe");
        Assert.Equal(Path.Combine(Root, "Apps"),
            ProcessStartDirectory.ResolveWorkingDirectory(exe, LocalAppData, UserProfile, SystemDirectory));
    }

    [Fact]
    public void ResolveWorkingDirectory_FallsBackWhenEmptyOrInsideInstallFolder()
    {
        // 비어 있으면 사용자 폴더.
        Assert.Equal(UserProfile,
            ProcessStartDirectory.ResolveWorkingDirectory("", LocalAppData, UserProfile, SystemDirectory));
        Assert.Equal(UserProfile,
            ProcessStartDirectory.ResolveWorkingDirectory(null, LocalAppData, UserProfile, SystemDirectory));

        // 실행 파일이 설치 폴더(current) 안이면 설치 폴더를 작업 디렉터리로 주지 않는다.
        string installExe = Path.Combine(LocalAppData, "TabWindow", "current", "TabWindow.exe");
        Assert.Equal(UserProfile,
            ProcessStartDirectory.ResolveWorkingDirectory(installExe, LocalAppData, UserProfile, SystemDirectory));
    }

    [Fact]
    public void ResolveWorkingDirectory_FallbackOrderIsUserProfileThenSystemDirectory()
    {
        Assert.Equal(SystemDirectory,
            ProcessStartDirectory.ResolveWorkingDirectory("", LocalAppData, "", SystemDirectory));
        Assert.Equal(SystemDirectory,
            ProcessStartDirectory.ResolveWorkingDirectory("", LocalAppData, null, SystemDirectory));
        Assert.Equal("", ProcessStartDirectory.ResolveWorkingDirectory("", LocalAppData, "", ""));
    }

    [Fact]
    public void ResolveStartupDirectory_ChangesOnlyWhenInsideInstallFolder()
    {
        string installCurrent = Path.Combine(LocalAppData, "TabWindow", "current");
        Assert.Equal(UserProfile,
            ProcessStartDirectory.ResolveStartupDirectory(installCurrent, LocalAppData, UserProfile, SystemDirectory));
        Assert.Equal(UserProfile,
            ProcessStartDirectory.ResolveStartupDirectory("", LocalAppData, UserProfile, SystemDirectory));
        Assert.Equal(UserProfile,
            ProcessStartDirectory.ResolveStartupDirectory(null, LocalAppData, UserProfile, SystemDirectory));

        // 이미 설치 폴더 밖이면 그대로 둔다.
        string projects = Path.Combine(Root, "Projects");
        Assert.Equal(projects,
            ProcessStartDirectory.ResolveStartupDirectory(projects, LocalAppData, UserProfile, SystemDirectory));

        // 사용자 폴더가 없으면 시스템 폴더로.
        Assert.Equal(SystemDirectory,
            ProcessStartDirectory.ResolveStartupDirectory(installCurrent, LocalAppData, "", SystemDirectory));
    }
}
