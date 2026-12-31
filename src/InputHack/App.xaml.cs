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

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
