using System.Windows;
using System.Windows.Threading;
using Pulsewall.Core;

namespace Pulsewall;

public partial class App : Application
{
    Mutex? _mutex;
    bool _ownsMutex;
    AppController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _mutex = new Mutex(true, @"Local\Pulsewall.SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            Shutdown(); // already running; the tray icon is there
            return;
        }

        DispatcherUnhandledException += OnUnhandled;
        Log.Write("Pulsewall starting");
        _controller = new AppController();
        _controller.Start();
        // "Pulsewall.exe --settings" opens the settings window straight away.
        if (e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase)) _controller.OpenSettings();
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Write($"Unhandled: {e.Exception}");
        e.Handled = true; // a wallpaper app should limp on rather than vanish
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        Log.Write("Pulsewall stopped");
        base.OnExit(e);
    }
}
