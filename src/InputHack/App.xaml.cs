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
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
