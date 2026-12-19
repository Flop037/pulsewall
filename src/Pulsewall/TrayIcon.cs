using System.Drawing;
using System.Drawing.Drawing2D;
using Pulsewall.Wallpaper;
using WinForms = System.Windows.Forms;

namespace Pulsewall;

/// <summary>Tray icon: left-click opens settings, right-click for Pause / Quit.</summary>
public sealed class TrayIcon : IDisposable
{
    readonly WinForms.NotifyIcon _icon;
    readonly WinForms.ToolStripMenuItem _pause;
    readonly Icon _image;

    public TrayIcon(Action openSettings, Action<bool> setPaused, Action quit, bool paused)
    {
        _image = CreateIcon();
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Settings…", null, (_, _) => openSettings());
        _pause = new WinForms.ToolStripMenuItem("Pause visualizer") { CheckOnClick = true, Checked = paused };
        _pause.CheckedChanged += (_, _) => setPaused(_pause.Checked);
        menu.Items.Add(_pause);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Quit Pulsewall", null, (_, _) => quit());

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

    public void SetPaused(bool paused)
    {
        if (_pause.Checked != paused) _pause.Checked = paused;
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
