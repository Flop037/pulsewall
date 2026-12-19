using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulsewall.Core;

namespace Pulsewall.Widgets;

/// <summary>
/// The apps installed on this PC (the same list as the Start menu's "All apps", Store apps included),
/// their icons, and opening them.
/// </summary>
public static class AppCatalog
{
    static List<LaunchApp>? _all;
    static readonly Dictionary<(string, int), BitmapSource?> Icons = [];

    /// <summary>All apps, sorted by name. Must run on the UI (STA) thread; cached after the first call.</summary>
    public static IReadOnlyList<LaunchApp> All()
    {
        if (_all != null) return _all;
        var list = new List<LaunchApp>();
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            dynamic shell = Activator.CreateInstance(type!)!;
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            foreach (dynamic item in folder.Items())
            {
                string name = item.Name, path = item.Path;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                // Skip uninstallers, help files and web links that sit in the Start menu next to apps.
                if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new LaunchApp(name, @"shell:AppsFolder\" + path));
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Could not list installed apps: {ex.Message}");
        }
        _all = list.DistinctBy(a => a.Target, StringComparer.OrdinalIgnoreCase)
                   .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return _all;
    }

    /// <summary>Opens the app. Returns false (and logs) if Windows couldn't.</summary>
    public static bool Launch(LaunchApp app)
    {
        try
        {
            if (app.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + app.Target + "\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(app.Target) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"Could not open {app.Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>The app's icon at <paramref name="size"/> pixels, with transparency; null if Windows has none.</summary>
    public static BitmapSource? Icon(string target, int size)
    {
        if (Icons.TryGetValue((target, size), out var cached)) return cached;
        BitmapSource? result = null;
        IntPtr hbmp = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(target, IntPtr.Zero, ref iid, out var factory) == 0 && factory != null)
            {
                // SIIGBF_ICONONLY (4) | SIIGBF_BIGGERSIZEOK (1): the real app icon, never a file thumbnail.
                if (factory.GetImage(new SIZE { cx = size, cy = size }, 0x5, out hbmp) == 0 && hbmp != IntPtr.Zero)
                    result = FromHBitmap(hbmp);
                Marshal.ReleaseComObject(factory);
            }
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidCastException)
        {
            Log.Write($"No icon for {target}: {ex.Message}");
        }
        finally
        {
            if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
        }
        Icons[(target, size)] = result;
        return result;
    }

    /// <summary>Copies a 32-bit HBITMAP's pixels as-is, so the alpha channel survives (CreateBitmapSourceFromHBitmap drops it).</summary>
    static BitmapSource? FromHBitmap(IntPtr hbmp)
    {
        var bm = new BITMAP();
        if (GetObject(hbmp, Marshal.SizeOf<BITMAP>(), ref bm) == 0 || bm.bmBitsPixel != 32 || bm.bmBits == IntPtr.Zero) return null;
        int stride = bm.bmWidthBytes;
        var src = BitmapSource.Create(bm.bmWidth, bm.bmHeight, 96, 96, PixelFormats.Pbgra32, null, bm.bmBits, stride * bm.bmHeight, stride);
        // The shell hands back a bottom-up bitmap: flip it the right way up.
        var flipped = new TransformedBitmap(src, new ScaleTransform(1, -1));
        var copy = new WriteableBitmap(flipped);
        copy.Freeze();
        return copy;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public IntPtr bmBits;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")]
    static extern int GetObject(IntPtr h, int size, ref BITMAP bm);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr h);
}
