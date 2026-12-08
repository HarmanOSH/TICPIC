using System.Windows;
using System.Windows.Threading;

namespace Ticpic.App;

public partial class App : Application
{
    public AppHost Host { get; } = new();
    private Services.SingleInstance? _instance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _instance = Services.SingleInstance.Acquire(() => Dispatcher.BeginInvoke(BringToFront));
        if (_instance == null)
        {
            Shutdown();
            return;
        }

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

    private void BringToFront()
    {
        var main = Host.Main;
        if (main == null)
            return;
        main.Show();
        if (main.WindowState == WindowState.Minimized)
            main.WindowState = WindowState.Normal;
        main.Activate();
        main.Topmost = true;
        main.Topmost = false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        Host.Dispose();
        base.OnExit(e);
    }
}
