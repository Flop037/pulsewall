using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Pulsewall.Core;

namespace Pulsewall.Widgets;

/// <summary>
/// A small card for one of the addable widgets: Calendar, System (CPU and RAM), Note, Countdown or Battery.
/// Everything is local: no network, no accounts. Each card refreshes only as often as it needs to.
/// </summary>
public sealed class ExtraWidget : Border
{
    readonly StackPanel _body = new();
    readonly DispatcherTimer _timer = new();
    WidgetItem _item = new();
    Color _ink = Colors.White, _accent = Colors.OrangeRed;
    bool _dark = true;

    // CPU sampling state.
    ulong _idle, _kernel, _user;
    readonly List<double> _cpuHistory = [];

    public string Id => _item.Id;

    public ExtraWidget()
    {
        IsHitTestVisible = false;
        CornerRadius = new CornerRadius(16);
        Padding = new Thickness(16, 14, 16, 14);
        Child = _body;
        CacheMode = new BitmapCache { SnapsToDevicePixels = true };
        _timer.Tick += (_, _) => Refresh();
        Unloaded += (_, _) => _timer.Stop();
        Loaded += (_, _) => { Refresh(); _timer.Start(); };
    }

    public void Apply(WidgetItem item, AppTheme theme, Color accent)
    {
        _item = item;
        _dark = theme == AppTheme.Dark;
        _accent = accent;
        _ink = _dark ? Colors.White : Color.FromRgb(0x1C, 0x1B, 0x22);
        Background = Brush(_dark ? Color.FromArgb(0x8C, 0x0E, 0x0F, 0x12) : Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
        _timer.Interval = item.Kind switch
        {
            WidgetKind.Countdown => TimeSpan.FromSeconds(1),
            WidgetKind.System => TimeSpan.FromSeconds(2),
            WidgetKind.Note => TimeSpan.FromHours(1),
            _ => TimeSpan.FromMinutes(1),
        };
        if (item.Kind == WidgetKind.System) GetSystemTimes(out _idle, out _kernel, out _user);
        Refresh();
    }

    void Refresh()
    {
        _body.Children.Clear();
        switch (_item.Kind)
        {
            case WidgetKind.Calendar: BuildCalendar(); break;
            case WidgetKind.System: BuildSystem(); break;
            case WidgetKind.Note: BuildNote(); break;
            case WidgetKind.Countdown: BuildCountdown(); break;
            case WidgetKind.Battery: BuildBattery(); break;
        }
    }

    // ---------------- Calendar ----------------

    void BuildCalendar()
    {
        var now = DateTime.Now;
        var culture = CultureInfo.CurrentCulture;
        var first = culture.DateTimeFormat.FirstDayOfWeek;
        _body.Children.Add(Label(culture.TextInfo.ToTitleCase(now.ToString("MMMM yyyy", culture)), 17, FontWeights.SemiBold, 0xFF, bottom: 8));

        var grid = new UniformGrid { Columns = 7 };
        for (int d = 0; d < 7; d++)
        {
            var name = culture.DateTimeFormat.AbbreviatedDayNames[((int)first + d) % 7];
            grid.Children.Add(Cell(name[..Math.Min(2, name.Length)], 0x88, FontWeights.SemiBold, false));
        }
        var days = WidgetText.MonthGrid(now.Year, now.Month, first);
        int rows = days[5, 0] == 0 ? (days[4, 0] == 0 ? 4 : 5) : 6;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < 7; c++)
            {
                int day = days[r, c];
                grid.Children.Add(Cell(day == 0 ? "" : day.ToString(), 0xDD, FontWeights.Normal, day == now.Day));
            }
        _body.Children.Add(grid);

        FrameworkElement Cell(string text, byte alpha, FontWeight weight, bool today)
        {
            var t = new TextBlock
            {
                Text = text, FontSize = 13, FontWeight = today ? FontWeights.Bold : weight,
                Foreground = Brush(today ? Readable(_accent) : WithAlpha(_ink, alpha)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            return new Border
            {
                Width = 30, Height = 26, CornerRadius = new CornerRadius(13), Child = t,
                Background = today ? Brush(_accent) : Brushes.Transparent,
            };
        }
    }

    // ---------------- System ----------------

    void BuildSystem()
    {
        double cpu = 0;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            cpu = WidgetText.CpuBusy(_idle, _kernel, _user, idle, kernel, user);
            (_idle, _kernel, _user) = (idle, kernel, user);
        }
        _cpuHistory.Add(cpu);
        if (_cpuHistory.Count > 40) _cpuHistory.RemoveAt(0);

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref mem);
        double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0, totalGb = mem.ullTotalPhys / 1073741824.0;

        _body.Width = 240;
        _body.Children.Add(Label("SYSTEM", 11, FontWeights.SemiBold, 0x99, bottom: 8));
        _body.Children.Add(Meter("CPU", cpu, $"{cpu:P0}"));
        _body.Children.Add(Spark());
        _body.Children.Add(Meter("RAM", mem.dwMemoryLoad / 100.0, $"{usedGb:0.0} / {totalGb:0} GB"));
    }

    FrameworkElement Meter(string name, double share, string value)
    {
        var top = new DockPanel { LastChildFill = false };
        var label = Label(name, 13, FontWeights.SemiBold, 0xDD);
        var val = Label(value, 13, FontWeights.Normal, 0xBB);
        DockPanel.SetDock(label, Dock.Left);
        DockPanel.SetDock(val, Dock.Right);
        top.Children.Add(label);
        top.Children.Add(val);
        var track = new Grid { Height = 6, Margin = new Thickness(0, 5, 0, 10) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Brush(WithAlpha(_ink, 0x22)) });
        track.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(3), Background = Brush(_accent), HorizontalAlignment = HorizontalAlignment.Left,
            Width = Math.Max(6, 208 * Math.Clamp(share, 0, 1)),
        });
        return new StackPanel { Children = { top, track } };
    }

    FrameworkElement Spark()
    {
        const double w = 208, h = 26;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            for (int i = 0; i < _cpuHistory.Count; i++)
            {
                var p = new Point(w - (_cpuHistory.Count - 1 - i) * (w / 39), h - _cpuHistory[i] * h);
                if (i == 0) ctx.BeginFigure(p, false, false);
                else ctx.LineTo(p, true, true);
            }
        }
        g.Freeze();
        return new System.Windows.Shapes.Path
        {
            Data = g, Stroke = Brush(WithAlpha(_accent, 0xCC)), StrokeThickness = 1.5, Width = w, Height = h,
            Margin = new Thickness(0, -4, 0, 10), StrokeLineJoin = PenLineJoin.Round,
        };
    }

    // ---------------- Note ----------------

    void BuildNote()
    {
        _body.MaxWidth = 300;
        _body.Width = double.NaN;
        _body.Children.Add(Label("NOTE", 11, FontWeights.SemiBold, 0x99, bottom: 6));
        var text = string.IsNullOrWhiteSpace(_item.Text) ? "Write your note in Settings â†’ Widgets." : _item.Text;
        var t = Label(text, 16, FontWeights.Normal, 0xEE);
        t.TextWrapping = TextWrapping.Wrap;
        _body.Children.Add(t);
    }

    // ---------------- Countdown ----------------

    void BuildCountdown()
    {
        _body.Width = double.NaN;
        var title = string.IsNullOrWhiteSpace(_item.Text) ? "COUNTDOWN" : _item.Text.ToUpperInvariant();
        _body.Children.Add(Label(title, 11, FontWeights.SemiBold, 0x99, bottom: 4));
        if (_item.Target is not { } target)
        {
            _body.Children.Add(Label("Set a date in Settings", 16, FontWeights.Normal, 0xCC));
            return;
        }
        var t = Label(WidgetText.Countdown(DateTime.Now, target), 34, FontWeights.SemiBold, 0xFF);
        t.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        _body.Children.Add(t);
        _body.Children.Add(Label(target.ToString("ddd d MMM, HH:mm", CultureInfo.CurrentCulture), 13, FontWeights.Normal, 0xAA));
    }

    // ---------------- Battery ----------------

    void BuildBattery()
    {
        var p = System.Windows.Forms.SystemInformation.PowerStatus;
        _body.Width = 200;
        _body.Children.Add(Label("BATTERY", 11, FontWeights.SemiBold, 0x99, bottom: 6));
        if (p.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery))
        {
            _body.Children.Add(Label("No battery (desktop PC)", 15, FontWeights.Normal, 0xCC));
            return;
        }
        double share = Math.Clamp(p.BatteryLifePercent, 0, 1);
        bool charging = p.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        _body.Children.Add(Meter(charging ? "Charging" : "On battery", share, $"{share:P0}"));
        if (!charging && p.BatteryLifeRemaining > 0)
        {
            var left = TimeSpan.FromSeconds(p.BatteryLifeRemaining);
            _body.Children.Add(Label($"About {(int)left.TotalHours} h {left.Minutes:00} min left", 13, FontWeights.Normal, 0xAA));
        }
    }

    // ---------------- Helpers ----------------

    TextBlock Label(string text, double size, FontWeight weight, byte alpha, double bottom = 0) => new()
    {
        Text = text, FontSize = size, FontWeight = weight, Foreground = Brush(WithAlpha(_ink, alpha)),
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Margin = new Thickness(0, 0, 0, bottom),
    };

    /// <summary>Black or white text, whichever reads better on the accent colour.</summary>
    static Color Readable(Color bg) => 0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B > 150 ? Color.FromRgb(0x14, 0x14, 0x18) : Colors.White;

    static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
}
