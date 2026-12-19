using System.IO;
using System.Runtime.InteropServices;
using Pulsewall.Core;

namespace Pulsewall.Wallpaper;

public enum WallpaperFit { Center = 0, Tile = 1, Stretch = 2, Fit = 3, Fill = 4, Span = 5 }

/// <summary>What Windows shows on one monitor: image file, how it's fitted, and the fill colour.</summary>
public sealed record MonitorWallpaper(string Path, WallpaperFit Fit, System.Windows.Media.Color Background);

/// <summary>
/// Reads per-monitor wallpaper through the shell's IDesktopWallpaper COM object
/// (each monitor can have its own image). Falls back to the single legacy path.
/// </summary>
public static class DesktopWallpaper
{
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        // Only the leading methods we call; vtable order must match the SDK header.
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        Rect GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(WallpaperFit position);
        WallpaperFit GetPosition();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    static readonly Guid ClsidDesktopWallpaper = new("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD");

    /// <summary>Wallpaper for the monitor whose pixel bounds match <paramref name="bounds"/>.</summary>
    public static MonitorWallpaper ForMonitor(System.Drawing.Rectangle bounds)
    {
        string path = "";
        var fit = WallpaperFit.Fill;
        uint bg = Native.GetSysColor(Native.COLOR_DESKTOP);
        object? com = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidDesktopWallpaper, throwOnError: true)!;
            com = Activator.CreateInstance(type);
            var dw = (IDesktopWallpaper)com!;
            fit = dw.GetPosition();
            bg = dw.GetBackgroundColor();
            uint count = dw.GetMonitorDevicePathCount();
            for (uint i = 0; i < count; i++)
            {
                string id = dw.GetMonitorDevicePathAt(i);
                Rect r;
                try { r = dw.GetMonitorRECT(id); } catch (COMException) { continue; } // monitor detached
                if (r.Left == bounds.Left && r.Top == bounds.Top && r.Right == bounds.Right && r.Bottom == bounds.Bottom)
                {
                    path = dw.GetWallpaper(id) ?? "";
                    break;
                }
            }
            if (path.Length == 0 || fit == WallpaperFit.Span) path = dw.GetWallpaper(null) ?? path;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or TypeLoadException)
        {
            Log.Write($"IDesktopWallpaper unavailable, using legacy path: {ex.Message}");
        }
        finally
        {
            if (com != null) Marshal.ReleaseComObject(com);
        }

        if (path.Length == 0 || !File.Exists(path)) path = Native.GetWallpaperPath();
        if (path.Length == 0 || !File.Exists(path))
        {
            // Spotlight / slideshow: Windows keeps the current image here.
            var transcoded = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
            path = File.Exists(transcoded) ? transcoded : "";
        }

        var color = System.Windows.Media.Color.FromRgb((byte)(bg & 0xFF), (byte)((bg >> 8) & 0xFF), (byte)((bg >> 16) & 0xFF));
        return new MonitorWallpaper(path, fit, color);
    }
}
