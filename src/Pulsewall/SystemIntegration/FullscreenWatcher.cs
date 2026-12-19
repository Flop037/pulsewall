using System.Text;
using System.Windows.Threading;
using Pulsewall.Core;
using Pulsewall.Wallpaper;

namespace Pulsewall.SystemIntegration;

/// <summary>Polls every second whether a full-screen app (game, video, slides) is in front.</summary>
public sealed class FullscreenWatcher : IDisposable
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly StringBuilder _cls = new(256);
    readonly Func<IEnumerable<Box>> _coveredMonitors;
    bool _active;

    /// <summary>Raised on the UI thread when the state flips.</summary>
    public event Action<bool>? Changed;
    public bool IsFullscreenActive => _active;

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
        if (_active) { _active = false; Changed?.Invoke(false); }
    }

    void Poll()
    {
        bool now = Check();
        if (now == _active) return;
        _active = now;
        Log.Write(now ? "Full-screen app detected; pausing." : "Full-screen app gone; resuming.");
        Changed?.Invoke(now);
    }

    bool Check()
    {
        Native.SHQueryUserNotificationState(out int state);
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;

        _cls.Clear();
        Native.GetClassName(fg, _cls, _cls.Capacity);
        Native.GetWindowRect(fg, out var r);
        var info = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST), ref info);
        var m = info.rcMonitor;
        return Fullscreen.ShouldPause(state, _cls.ToString(),
            new Box(r.Left, r.Top, r.Right, r.Bottom), new Box(m.Left, m.Top, m.Right, m.Bottom), _coveredMonitors());
    }

    public void Dispose() => _timer.Stop();
}
