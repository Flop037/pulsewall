using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Pulsewall.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace Pulsewall.Wallpaper;

/// <summary>
/// Puts one WPF window per covered monitor on the desktop's wallpaper layer, behind the icons.
/// Handles both shell layouts:
///  - classic (Win10 / Win11 before 24H2): a WorkerW sibling of the icon host is created by message 0x052C;
///  - newer (Win11 24H2+): WorkerW lives inside Progman and the icon view is layered, so our windows
///    become children of Progman placed just below SHELLDLL_DefView.
/// Rebuilds itself if Explorer restarts or the monitor layout changes.
/// </summary>
public sealed class DesktopHost : IDisposable
{
    public delegate WallpaperWindow WindowFactory(Drawing.Rectangle bounds, Drawing.Rectangle virtualScreen, Drawing.Rectangle workArea);

    readonly WindowFactory _factory;
    readonly DispatcherTimer _watchdog;
    readonly List<(WallpaperWindow Window, IntPtr Hwnd)> _windows = [];
    IntPtr _parent;
    IReadOnlyCollection<string> _chosen;
    MonitorMode _legacy;
    bool _dirty = true, _disposed;

    public IReadOnlyList<WallpaperWindow> Windows => _windows.Select(w => w.Window).ToList();

    /// <summary>Raised after the set of windows was (re)built.</summary>
    public event Action? WindowsChanged;

    public DesktopHost(WindowFactory factory, IReadOnlyCollection<string> screens, MonitorMode legacy)
    {
        _factory = factory;
        _chosen = screens.ToList();
        _legacy = legacy;
        _watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _watchdog.Tick += (_, _) => EnsureAttached();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    /// <summary>Changes which screens are covered; rebuilds the windows only if the choice changed.</summary>
    public void SetScreens(IReadOnlyCollection<string> screens, MonitorMode legacy)
    {
        if (legacy == _legacy && screens.Count == _chosen.Count && screens.All(_chosen.Contains)) return;
        _chosen = screens.ToList();
        _legacy = legacy;
        _dirty = true;
        EnsureAttached();
    }

    static WinForms.Screen[] Selected(IReadOnlyCollection<string> chosen, MonitorMode legacy)
    {
        var all = WinForms.Screen.AllScreens;
        var info = all.Select(s => new ScreenChoice.Screen(s.DeviceName, s.Primary, s.Bounds.Left, s.Bounds.Top)).ToList();
        return ScreenChoice.Select(info, chosen, legacy).Select(i => all[i]).ToArray();
    }

    public void Start()
    {
        EnsureAttached();
        _watchdog.Start();
    }

    void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        // Monitor plugged/unplugged, resolution or scaling changed. Give Explorer a moment to settle.
        _dirty = true;
        _watchdog.Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(1200);
            EnsureAttached();
        });
    }

    bool AllHealthy() =>
        _windows.Count > 0 && Native.IsWindow(_parent) &&
        _windows.All(w => Native.IsWindow(w.Hwnd) && Native.GetParent(w.Hwnd) == _parent);

    void EnsureAttached()
    {
        if (_disposed) return;
        if (!_dirty && AllHealthy()) return;
        if (_windows.Count > 0 && !_dirty) Log.Write("Wallpaper layer lost (Explorer restarted?). Re-attaching.");

        CloseAll();
        var parent = FindDesktopParent(out var defView);
        if (parent == IntPtr.Zero)
        {
            Log.Write("Could not find the desktop wallpaper layer yet; will retry.");
            return;
        }

        var virt = WinForms.SystemInformation.VirtualScreen;
        var screens = Selected(_chosen, _legacy);
        foreach (var screen in screens)
        {
            var window = _factory(screen.Bounds, virt, screen.WorkingArea);
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            var raised = defView != IntPtr.Zero;
            // Raised desktop (Win11 24H2+): Progman has no drawing surface of its own
            // (WS_EX_NOREDIRECTIONBITMAP), so only a layered child gets composed on screen.
            if (raised) KeepLayered(hwnd);
            MakeChild(hwnd);
            Native.SetParent(hwnd, parent);
            if (raised) // sit right below the icons
                Native.SetWindowPos(hwnd, defView, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | Native.SWP_NOMOVE);
            window.Show();
            var b = screen.Bounds;
            // Parent coordinates start at the virtual-screen origin.
            Native.SetWindowPos(hwnd, IntPtr.Zero, b.Left - virt.Left, b.Top - virt.Top, b.Width, b.Height,
                Native.SWP_NOACTIVATE | Native.SWP_NOZORDER | Native.SWP_SHOWWINDOW | Native.SWP_FRAMECHANGED);
            if (raised && !Native.SetLayeredWindowAttributes(hwnd, 0, 255, Native.LWA_ALPHA))
                Log.Write($"Could not make the wallpaper window layered (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}); it may be invisible.");
            _windows.Add((window, hwnd));
        }

        _parent = parent;
        _dirty = false;
        Log.Write($"Covering {_windows.Count} monitor(s) ({(defView != IntPtr.Zero ? "raised-desktop" : "classic")} layout).");
        WindowsChanged?.Invoke();
    }

    // WPF removes WS_EX_LAYERED from its windows unless AllowsTransparency is on (which uses the
    // slow UpdateLayeredWindow path). A subclass in front of WPF's window procedure puts it back
    // on every ex-style change. Kept in a static field so the delegate is never collected.
    static readonly Native.SubclassProc LayeredKeeper = (hwnd, msg, wParam, lParam, _, _) =>
    {
        var result = Native.DefSubclassProc(hwnd, msg, wParam, lParam);
        if (msg == Native.WM_STYLECHANGING && (int)wParam == Native.GWL_EXSTYLE)
        {
            var ss = System.Runtime.InteropServices.Marshal.PtrToStructure<Native.STYLESTRUCT>(lParam);
            ss.styleNew |= (uint)Native.WS_EX_LAYERED;
            System.Runtime.InteropServices.Marshal.StructureToPtr(ss, lParam, false);
        }
        return result;
    };

    static void KeepLayered(IntPtr hwnd)
    {
        Native.SetWindowSubclass(hwnd, LayeredKeeper, 1, IntPtr.Zero);
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_LAYERED));
        Native.SetLayeredWindowAttributes(hwnd, 0, 255, Native.LWA_ALPHA);
    }

    /// <summary>Returns the window our wallpaper windows must be children of.</summary>
    static IntPtr FindDesktopParent(out IntPtr raisedDefView)
    {
        raisedDefView = IntPtr.Zero;
        var progman = Native.FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return IntPtr.Zero;

        // Ask Explorer to create the WorkerW that sits behind the icons.
        Native.SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), Native.SMTO_NORMAL, 1000, out _);
        Native.SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, Native.SMTO_NORMAL, 1000, out _);

        var defView = Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero && Native.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null) != IntPtr.Zero)
        {
            raisedDefView = defView;
            return progman;
        }

        // Classic layout: find the top-level window holding the icons; the WorkerW after it is ours.
        IntPtr workerW = IntPtr.Zero;
        Native.EnumWindows((top, _) =>
        {
            if (Native.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                workerW = Native.FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
            return true;
        }, IntPtr.Zero);
        return workerW;
    }

    /// <summary>Child window, not a popup; never in Alt+Tab, never takes focus or clicks.</summary>
    static void MakeChild(IntPtr hwnd)
    {
        var style = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE);
        style = (style & ~Native.WS_POPUP) | Native.WS_CHILD;
        Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, new IntPtr(style));
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        ex = (ex & ~Native.WS_EX_APPWINDOW) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT;
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
    }

    void CloseAll()
    {
        foreach (var (window, _) in _windows)
        {
            // The clickable widgets are their own windows: close them first, because Close() on a
            // wallpaper window whose HWND died with Explorer can throw and leave them behind as duplicates.
            window.ClosePinned();
            try { window.Close(); } catch { /* HWND may already be gone with Explorer */ }
        }
        _windows.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watchdog.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        CloseAll();
        RepaintDesktop();
    }

    /// <summary>Re-applies the current wallpaper so no stale frame stays behind the icons.</summary>
    static void RepaintDesktop()
    {
        var path = Native.GetWallpaperPath();
        if (!string.IsNullOrEmpty(path))
            Native.SystemParametersInfo(Native.SPI_SETDESKWALLPAPER, 0, path, 0); // 0 = don't persist
    }
}
