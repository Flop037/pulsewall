using System.Drawing;
using System.Drawing.Drawing2D;
using Pulsewall.Wallpaper;
using WinForms = System.Windows.Forms;

namespace Pulsewall;

/// <summary>The one-click switches in the tray menu.</summary>
public enum TrayToggle { Clock, NowPlaying, VisualizerPaused }

/// <summary>
/// Tray icon: left-click opens settings; right-click has one-click switches for the clock,
/// the now-playing card and the visualizer, each on its own, plus Quit.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    readonly WinForms.NotifyIcon _icon;
    readonly Dictionary<TrayToggle, WinForms.ToolStripMenuItem> _toggles = [];
    readonly Icon _image;
    bool _syncing;

    public TrayIcon(Action openSettings, Action<TrayToggle, bool> toggled, Action quit, Func<TrayToggle, bool> current)
    {
        _image = CreateIcon();
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Settings…", null, (_, _) => openSettings());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        Add(TrayToggle.Clock, "Show clock");
        Add(TrayToggle.NowPlaying, "Show now playing");
        Add(TrayToggle.VisualizerPaused, "Pause visualizer");
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Quit Pulsewall", null, (_, _) => quit());

        void Add(TrayToggle which, string text)
        {
            var item = new WinForms.ToolStripMenuItem(text) { CheckOnClick = true, Checked = current(which) };
            item.CheckedChanged += (_, _) => { if (!_syncing) toggled(which, item.Checked); };
            menu.Items.Add(item);
            _toggles[which] = item;
        }

        _icon = new WinForms.NotifyIcon
        {
            Icon = _image,
            Text = "Pulsewall",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) openSettings();
        };
    }

    /// <summary>Keeps the ticks in step when a switch changes in Settings.</summary>
    public void Sync(TrayToggle which, bool on)
    {
        var item = _toggles[which];
        if (item.Checked == on) return;
        _syncing = true;
        item.Checked = on;
        _syncing = false;
    }

    /// <summary>Draws four little bars so we ship no binary assets.</summary>
    static Icon CreateIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(Color.FromArgb(0xFF, 0x6B, 0x35));
            int[] heights = [14, 26, 20, 10];
            for (int i = 0; i < heights.Length; i++)
            {
                int x = 3 + i * 7, h = heights[i];
                using var path = Rounded(new Rectangle(x, 30 - h, 5, h), 2);
                g.FillPath(brush, path);
            }
        }
        IntPtr h2 = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(h2).Clone(); }
        finally { Native.DestroyIcon(h2); }
    }

    static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
        p.CloseFigure();
        return p;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        _image.Dispose();
    }
}
