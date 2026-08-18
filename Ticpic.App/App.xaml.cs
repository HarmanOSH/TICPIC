using System.Windows;
using System.Windows.Threading;

namespace Ticpic.App;

public partial class App : Application
{
    public AppHost Host { get; } = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Services.SessionLog.Write(args.Exception.ToString());
            MessageBox.Show(args.Exception.Message, "TICPIC", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var main = new MainWindow(Host);
        Host.AttachMain(main);
        main.Show();
        await Host.BootAsync();
        main.OnEngineReady();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Host.Dispose();
        base.OnExit(e);
    }
}
