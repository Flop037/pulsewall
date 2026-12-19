using System.Windows.Interop;
using System.Windows.Threading;
using Pulsewall.Core;
using WinForms = System.Windows.Forms;

namespace Pulsewall.Wallpaper;

/// <summary>
/// Puts a WPF window on the desktop's wallpaper layer, behind the icons.
/// Handles both shell layouts:
///  - classic (Win10 / Win11 before 24H2): a WorkerW sibling of the icon host is created by message 0x052C;
///  - newer (Win11 24H2+): WorkerW lives inside Progman and the icon view is layered, so we
///    become a child of Progman placed just below SHELLDLL_DefView.
/// It re-attaches automatically if Explorer restarts.
/// </summary>
public sealed class DesktopHost : IDisposable
{
    readonly Func<WallpaperWindow> _factory;
    readonly DispatcherTimer _watchdog;
    WallpaperWindow? _window;
    IntPtr _hwnd, _parent;
    bool _disposed;

    public WallpaperWindow? Window => _window;
    public event Action<WallpaperWindow>? WindowCreated;

    public DesktopHost(Func<WallpaperWindow> factory)
    {
        _factory = factory;
        _watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _watchdog.Tick += (_, _) => EnsureAttached();
    }

    public void Start()
    {
        EnsureAttached();
        _watchdog.Start();
    }

    void EnsureAttached()
    {
        if (_disposed) return;
        if (_window != null && Native.IsWindow(_hwnd) && Native.IsWindow(_parent) && Native.GetParent(_hwnd) == _parent)
            return;

        if (_window != null)
        {
            Log.Write("Wallpaper layer lost (Explorer restarted?). Re-attaching.");
            try { _window.Close(); } catch { /* HWND may already be gone */ }
            _window = null;
        }

        var window = _factory();
        var helper = new WindowInteropHelper(window);
        var hwnd = helper.EnsureHandle();

        if (!TryAttach(hwnd, out var parent))
        {
            Log.Write("Could not find the desktop wallpaper layer yet; will retry.");
            window.Close();
            return;
        }

        _window = window;
        _hwnd = hwnd;
        _parent = parent;
        window.Show();
        PlaceOnPrimaryMonitor();
        WindowCreated?.Invoke(window);
    }

    bool TryAttach(IntPtr hwnd, out IntPtr parent)
    {
        parent = IntPtr.Zero;
        var progman = Native.FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return false;

        // Ask Explorer to create the WorkerW that sits behind the icons.
        Native.SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), Native.SMTO_NORMAL, 1000, out _);
        Native.SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, Native.SMTO_NORMAL, 1000, out _);

        // Become a child window, not a popup, and stay out of Alt+Tab / focus.
        var style = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE);
        style = (style & ~Native.WS_POPUP) | Native.WS_CHILD;
        Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, new IntPtr(style));
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        ex = (ex & ~Native.WS_EX_APPWINDOW) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT;
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));

        var defViewInProgman = Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defViewInProgman != IntPtr.Zero && Native.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null) != IntPtr.Zero)
        {
            // Raised-desktop layout (Win11 24H2+).
            Native.SetParent(hwnd, progman);
            Native.SetWindowPos(hwnd, defViewInProgman, 0, 0, 0, 0, Native.SWP_NOACTIVATE | 0x0001 /*NOSIZE*/ | 0x0002 /*NOMOVE*/);
            parent = progman;
            Log.Write("Attached to Progman below SHELLDLL_DefView (raised-desktop layout).");
            return true;
        }

        // Classic layout: find the top-level window holding the icons, the WorkerW after it is ours.
        IntPtr workerW = IntPtr.Zero;
        Native.EnumWindows((top, _) =>
        {
            if (Native.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                workerW = Native.FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
            return true;
        }, IntPtr.Zero);

        if (workerW == IntPtr.Zero) return false;
        Native.SetParent(hwnd, workerW);
        parent = workerW;
        Log.Write("Attached to WorkerW (classic layout).");
        return true;
    }

    /// <summary>Covers the primary monitor. Parent coordinates start at the virtual-screen origin.</summary>
    public void PlaceOnPrimaryMonitor()
    {
        if (_window == null) return;
        var screen = WinForms.Screen.PrimaryScreen!;
        var virt = WinForms.SystemInformation.VirtualScreen;
        var b = screen.Bounds;
        Native.SetWindowPos(_hwnd, IntPtr.Zero, b.Left - virt.Left, b.Top - virt.Top, b.Width, b.Height,
            Native.SWP_NOACTIVATE | Native.SWP_NOZORDER | Native.SWP_SHOWWINDOW | Native.SWP_FRAMECHANGED);
        // Keep the bars above the taskbar.
        _window.SetReservedBottomPixels(b.Bottom - screen.WorkingArea.Bottom);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watchdog.Stop();
        try { _window?.Close(); } catch { }
        _window = null;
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
