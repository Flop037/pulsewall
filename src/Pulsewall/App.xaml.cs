using System.Windows;
using System.Windows.Threading;
using Pulsewall.Core;

namespace Pulsewall;

public partial class App : Application
{
    Mutex? _mutex;
    bool _ownsMutex;
    AppController? _controller;
    EventWaitHandle? _showEvent;
    RegisteredWaitHandle? _showWait;
    const string ShowEventName = @"Local\Pulsewall.ShowSettings";

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int processId);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool background = e.Args.Contains("--background", StringComparer.OrdinalIgnoreCase);
        _mutex = new Mutex(true, @"Local\Pulsewall.SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            // Already running (e.g. clicked again on the taskbar or Start menu): ask that copy to show Settings.
            if (!background && EventWaitHandle.TryOpenExisting(ShowEventName, out var show))
            {
                // Windows only lets the app you just clicked come to the front. Pass that right on to the
                // running copy, or Settings opens behind whatever window you're using.
                foreach (var other in System.Diagnostics.Process.GetProcessesByName("Pulsewall"))
                    if (other.Id != Environment.ProcessId) AllowSetForegroundWindow(other.Id);
                using (show) show.Set();
            }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => Dispatcher.BeginInvoke(() => _controller?.OpenSettings()), null, Timeout.Infinite, executeOnlyOnce: false);

        DispatcherUnhandledException += OnUnhandled;
        Log.Write("Pulsewall starting");
        _controller = new AppController();
        _controller.Start();
        // Opened by hand (taskbar, Start menu, the exe): show Settings so something visibly happens.
        // Starting with Windows passes --background and stays quietly in the tray.
        if (!background) _controller.OpenSettings();
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Write($"Unhandled: {e.Exception}");
        e.Handled = true; // a wallpaper app should limp on rather than vanish
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showWait?.Unregister(null);
        _showEvent?.Dispose();
        _controller?.Dispose();
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        Log.Write("Pulsewall stopped");
        base.OnExit(e);
    }
}
