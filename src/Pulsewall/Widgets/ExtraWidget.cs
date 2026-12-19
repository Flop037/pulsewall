using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pulsewall.Core;
using Pulsewall.Media;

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

    void OnFeed()
    {
        if (_item.Kind is WidgetKind.Events or WidgetKind.Weather) Refresh();
    }

    public ExtraWidget()
    {
        IsHitTestVisible = false;
        CornerRadius = new CornerRadius(16);
        Padding = new Thickness(16, 14, 16, 14);
        Child = _body;
        CacheMode = new BitmapCache { SnapsToDevicePixels = true };
        _timer.Tick += (_, _) => Refresh();
        Unloaded += (_, _) => { _timer.Stop(); Feeds.Updated -= OnFeed; };
        Loaded += (_, _) => { Feeds.Updated += OnFeed; Refresh(); _timer.Start(); };
    }

    bool _use24h = true;
    TrackInfo? _track;

    /// <summary>The playing song, for {song} and {artist} in custom widgets.</summary>
    public void SetTrack(TrackInfo? track)
    {
        _track = track;
        if (_item.Kind == WidgetKind.Custom) Refresh();
    }

    public void Apply(WidgetItem item, AppTheme theme, Color accent, bool use24h = true)
    {
        _item = item;
        _use24h = use24h;
        _dark = theme == AppTheme.Dark;
        _accent = accent;
        _ink = _dark ? Colors.White : Color.FromRgb(0x1C, 0x1B, 0x22);
        bool card = item.Kind != WidgetKind.Custom || item.Card;
        Background = card ? Brush(_dark ? Color.FromArgb(0x8C, 0x0E, 0x0F, 0x12) : Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent;
        // Without the card, a soft shadow keeps the text readable on any background.
        _body.Effect = card ? null : new DropShadowEffect { BlurRadius = 16, ShadowDepth = 0, Opacity = _dark ? 0.6 : 0.7, Color = _dark ? Colors.Black : Colors.White };
        _timer.Interval = item.Kind switch
        {
            WidgetKind.Countdown => TimeSpan.FromSeconds(1),
            WidgetKind.Custom => TimeSpan.FromSeconds(item.Blocks.Any(b => b.Text.Contains("{seconds}") || b.Text.Contains("{cpu}")) ? 1 : 15),
            WidgetKind.System => TimeSpan.FromSeconds(2),
            WidgetKind.Note => TimeSpan.FromHours(1),
            WidgetKind.Events or WidgetKind.Weather => TimeSpan.FromMinutes(1), // re-reads the cache; downloads are rarer
            _ => TimeSpan.FromMinutes(1),
        };
        if (item.Kind is WidgetKind.System or WidgetKind.Custom) GetSystemTimes(out _idle, out _kernel, out _user);
        Refresh();
    }

    void Refresh()
    {
        _body.Children.Clear();
        _body.Width = double.NaN;
        _body.MaxWidth = double.PositiveInfinity;
        switch (_item.Kind)
        {
            case WidgetKind.Custom: BuildCustom(); break;
            case WidgetKind.Events: BuildEvents(); break;
            case WidgetKind.Weather: BuildWeather(); break;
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

    // ---------------- Calendar events ----------------

    void BuildEvents()
    {
        _body.Width = 280;
        _body.Children.Add(Label("UP NEXT", 11, FontWeights.SemiBold, 0x99, bottom: 8));
        var url = Feeds.CalendarUrl(_item.Url);
        if (url == null)
        {
            _body.Children.Add(Wrap(Label("Paste your calendar's iCal link in Settings → Widgets.", 14, FontWeights.Normal, 0xCC)));
            return;
        }
        var (body, error) = Feeds.Get(url, TimeSpan.FromMinutes(15));
        if (body == null)
        {
            _body.Children.Add(Label(error ?? "Loading…", 14, FontWeights.Normal, 0xAA));
            return;
        }
        List<CalendarEvent> events;
        try { events = Ical.Upcoming(body, DateTime.Now, days: 30, max: 5); }
        catch (Exception ex)
        {
            Log.Write($"Calendar could not be read: {ex.Message}");
            _body.Children.Add(Label("That link isn't a calendar", 14, FontWeights.Normal, 0xAA));
            return;
        }
        if (events.Count == 0)
        {
            _body.Children.Add(Label("Nothing in the next 30 days", 14, FontWeights.Normal, 0xAA));
            return;
        }
        var culture = CultureInfo.CurrentCulture;
        foreach (var e in events)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = true };
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = Brush(_accent), Margin = new Thickness(0, 2, 10, 2) };
            DockPanel.SetDock(bar, Dock.Left);
            row.Children.Add(bar);
            string when = (e.Start.Date - DateTime.Today).Days switch
            {
                0 => "Today",
                1 => "Tomorrow",
                < 7 => culture.TextInfo.ToTitleCase(e.Start.ToString("dddd", culture)),
                _ => e.Start.ToString("d MMM", culture),
            };
            if (!e.AllDay) when += ", " + e.Start.ToString(_use24h ? "HH:mm" : "h:mm tt", culture);
            var title = Label(e.Title, 15, FontWeights.SemiBold, 0xEE);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(new StackPanel { Children = { title, Label(when, 12, FontWeights.Normal, 0xAA) } });
            _body.Children.Add(row);
        }
    }

    // ---------------- Weather ----------------

    void BuildWeather()
    {
        _body.Width = 250;
        if (_item.Latitude is not { } lat || _item.Longitude is not { } lon)
        {
            _body.Children.Add(Label("WEATHER", 11, FontWeights.SemiBold, 0x99, bottom: 6));
            _body.Children.Add(Wrap(Label("Choose a city in Settings → Widgets.", 14, FontWeights.Normal, 0xCC)));
            return;
        }
        _body.Children.Add(Label(_item.Place.ToUpperInvariant(), 11, FontWeights.SemiBold, 0x99, bottom: 4));
        var (body, error) = Feeds.Get(Weather.ForecastUrl(lat, lon), TimeSpan.FromMinutes(30));
        if (body == null)
        {
            _body.Children.Add(Label(error ?? "Loading…", 14, FontWeights.Normal, 0xAA));
            return;
        }
        WeatherNow w;
        try { w = Weather.ParseForecast(body); }
        catch (Exception ex)
        {
            Log.Write($"Weather could not be read: {ex.Message}");
            _body.Children.Add(Label("No weather right now", 14, FontWeights.Normal, 0xAA));
            return;
        }
        var icon = new TextBlock
        {
            Text = Weather.Glyph(w.Code, w.IsDay), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 40, Foreground = Brush(_accent), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
        };
        var temp = Label($"{Math.Round(w.Temperature):0}°", 44, FontWeights.Light, 0xFF);
        temp.FontFamily = new FontFamily("Segoe UI Variable Display Light, Segoe UI Light");
        var now = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, temp } };
        _body.Children.Add(now);
        _body.Children.Add(Label($"{Weather.Describe(w.Code)} · wind {Math.Round(w.Wind):0} km/h", 13, FontWeights.Normal, 0xBB, bottom: 10));

        var culture = CultureInfo.CurrentCulture;
        var days = new UniformGrid { Columns = Math.Min(4, w.Days.Count) };
        foreach (var d in w.Days.Take(4))
        {
            string name = d.Date == DateTime.Today ? "Today" : culture.TextInfo.ToTitleCase(d.Date.ToString("ddd", culture));
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            col.Children.Add(Centre(Label(name, 12, FontWeights.SemiBold, 0x99)));
            col.Children.Add(Centre(new TextBlock
            {
                Text = Weather.Glyph(d.Code, true), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 18, Foreground = Brush(WithAlpha(_ink, 0xDD)), Margin = new Thickness(0, 4, 0, 4),
            }));
            col.Children.Add(Centre(Label($"{Math.Round(d.Max):0}° {Math.Round(d.Min):0}°", 12, FontWeights.Normal, 0xCC)));
            days.Children.Add(col);
        }
        _body.Children.Add(days);
    }

    static TextBlock Wrap(TextBlock t)
    {
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    static T Centre<T>(T e) where T : FrameworkElement
    {
        e.HorizontalAlignment = HorizontalAlignment.Center;
        return e;
    }

    // ---------------- Custom ----------------

    void BuildCustom()
    {
        var align = _item.Align switch
        {
            BlockAlign.Center => HorizontalAlignment.Center,
            BlockAlign.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left,
        };
        if (_item.Blocks.Count == 0)
        {
            _body.Children.Add(Label("Add blocks to this widget in Settings → Widgets.", 15, FontWeights.Normal, 0xCC));
            return;
        }
        var values = CurrentValues();
        foreach (var b in _item.Blocks)
        {
            FrameworkElement? e = b.Kind switch
            {
                BlockKind.Text => CustomText(b, values),
                BlockKind.Image => CustomImage(b),
                BlockKind.Line => new Border { Height = 1, Margin = new Thickness(0, 6, 0, 6), Background = Brush(WithAlpha(ColorOf(b), 0x55)), MinWidth = 120 },
                BlockKind.Space => new Border { Height = b.Size },
                _ => null,
            };
            if (e == null) continue;
            if (b.Kind != BlockKind.Line) e.HorizontalAlignment = align;
            _body.Children.Add(e);
        }
    }

    WidgetText.Values CurrentValues()
    {
        double cpu = 0;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            cpu = WidgetText.CpuBusy(_idle, _kernel, _user, idle, kernel, user);
            (_idle, _kernel, _user) = (idle, kernel, user);
        }
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref mem);
        var power = System.Windows.Forms.SystemInformation.PowerStatus;
        double? battery = power.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) ? null : power.BatteryLifePercent;
        return new(DateTime.Now, _use24h, _track?.Title ?? "", _track?.Artist ?? "", cpu,
                   (mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0, mem.ullTotalPhys / 1073741824.0, battery);
    }

    TextBlock CustomText(WidgetBlock b, WidgetText.Values values)
    {
        var t = new TextBlock
        {
            Text = WidgetText.Expand(b.Text, values),
            FontSize = b.Size,
            Foreground = Brush(ColorOf(b)),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 520,
            TextAlignment = _item.Align switch { BlockAlign.Center => TextAlignment.Center, BlockAlign.Right => TextAlignment.Right, _ => TextAlignment.Left },
        };
        (t.FontFamily, t.FontWeight) = b.Font switch
        {
            BlockFont.Light => (new FontFamily("Segoe UI Variable Display Light, Segoe UI Light"), FontWeights.Light),
            BlockFont.Bold => (new FontFamily("Segoe UI Variable Display, Segoe UI"), FontWeights.Bold),
            BlockFont.Mono => (new FontFamily("Cascadia Mono, Consolas"), FontWeights.Normal),
            BlockFont.Serif => (new FontFamily("Georgia, Cambria"), FontWeights.Normal),
            _ => (new FontFamily("Segoe UI Variable Text, Segoe UI"), FontWeights.Normal),
        };
        return t;
    }

    readonly Dictionary<string, BitmapSource?> _images = [];

    FrameworkElement? CustomImage(WidgetBlock b)
    {
        if (string.IsNullOrWhiteSpace(b.Path)) return null;
        if (!_images.TryGetValue(b.Path, out var img))
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.UriSource = new Uri(b.Path);
                bi.CacheOption = BitmapCacheOption.OnLoad; // don't keep the file locked
                bi.DecodePixelHeight = 400;
                bi.EndInit();
                bi.Freeze();
                img = bi;
            }
            catch (Exception ex)
            {
                Log.Write($"Custom widget image '{b.Path}' could not be read: {ex.Message}");
                img = null;
            }
            _images[b.Path] = img;
        }
        if (img == null) return null;
        double h = Math.Clamp(b.Size * 4, 32, 400);
        var image = new Image { Source = img, Height = h, Stretch = Stretch.Uniform };
        return new Border
        {
            CornerRadius = new CornerRadius(10), Child = image, Margin = new Thickness(0, 2, 0, 6),
            Clip = null,
        };
    }

    Color ColorOf(WidgetBlock b) => b.Color switch
    {
        "accent" => _accent,
        { Length: 7 } hex => (Color)ColorConverter.ConvertFromString(hex),
        _ => _ink,
    };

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
