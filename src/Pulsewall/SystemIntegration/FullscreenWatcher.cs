using System.Text;
using System.Windows.Threading;
using Pulsewall.Core;
using Pulsewall.Wallpaper;

namespace Pulsewall.SystemIntegration;

/// <summary>
/// Polls every second which covered monitor (if any) has a full-screen app (game, video, slides)
/// in front. Only that monitor's visualizer pauses; the others keep running.
/// </summary>
public sealed class FullscreenWatcher : IDisposable
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly StringBuilder _cls = new(256);
    readonly Func<IEnumerable<Box>> _coveredMonitors;
    Box? _monitor;

    /// <summary>Raised on the UI thread when the full-screen monitor changes.</summary>
    public event Action? Changed;

    /// <summary>Bounds of the covered monitor hidden by a full-screen app, or null.</summary>
    public Box? FullscreenMonitor => _monitor;

    /// <param name="coveredMonitors">Pixel bounds of the monitors we currently draw on.</param>
    public FullscreenWatcher(Func<IEnumerable<Box>> coveredMonitors)
    {
        _coveredMonitors = coveredMonitors;
        _timer.Tick += (_, _) => Poll();
    }

    public void Start() => _timer.Start();

    public void Stop()
    {
        _timer.Stop();
        if (_monitor != null) { _monitor = null; Changed?.Invoke(); }
    }

    void Poll()
    {
        var now = Check();
        if (now == _monitor) return;
        _monitor = now;
        Log.Write(now is { } m
            ? $"Full-screen app on monitor at {m.Left},{m.Top}; pausing that monitor."
            : "Full-screen app gone; resuming.");
        Changed?.Invoke();
    }

    Box? Check()
    {
        Native.SHQueryUserNotificationState(out int state);
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return null;

        _cls.Clear();
        Native.GetClassName(fg, _cls, _cls.Capacity);
        Native.GetWindowRect(fg, out var r);
        var info = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST), ref info);
        var m = new Box(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom);
        return Fullscreen.ShouldPause(state, _cls.ToString(), new Box(r.Left, r.Top, r.Right, r.Bottom), m, _coveredMonitors())
            ? m : null;
    }

    public void Dispose() => _timer.Stop();
}
