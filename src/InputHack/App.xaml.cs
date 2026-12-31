using System.IO;
using System.Windows;
using Velopack;

namespace InputHack;

public partial class App : Application
{
}

internal static class AppEntryPoint
{
    [STAThread]
    private static void Main()
    {
        // 앱내 업데이트는 UpdateManager로 직접 적용하되, 그 적용이 끝나지 못한 채 앱이 다시 켜지면
        // 다음 실행 때 Velopack이 받아 둔 새 버전을 자동으로 적용하도록 자동 적용을 켜 둔 채로 둔다.
        VelopackApp.Build().Run();

        MoveWorkingDirectoryOutOfInstallFolder();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    /// <summary>
    /// 탭윈도우가 설치 폴더(%LOCALAPPDATA%\TabWindow\current)를 작업 디렉터리로 물려받은 채 시작되면
    /// 여기서 실행하는 외부 앱·WebView2 자식 프로세스가 그 폴더 핸들을 잡아 Velopack 업데이트가
    /// 설치 폴더를 바꾸지 못한다("다른 프로세스가 파일을 사용 중"). 작업 디렉터리를 사용자 폴더로 옮긴다.
    /// </summary>
    private static void MoveWorkingDirectoryOutOfInstallFolder()
    {
        try
        {
            string? safe = ProcessStartDirectory.SafeStartupWorkingDirectory();
            if (safe is not null)
                Environment.CurrentDirectory = safe;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 작업 디렉터리 변경 실패가 시작을 막지 않는다.
        }
    }
}
