using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulsewall.Core;

namespace Pulsewall.Settings;

/// <summary>Edits the shared settings object live; the controller applies and saves.</summary>
public partial class SettingsWindow : Window
{
    static readonly string[] Positions = ["Top left", "Top right", "Bottom left", "Bottom right", "Centre"];

    readonly AppSettings _s;
    readonly Action _changed;
    bool _loading = true;

    public SettingsWindow(AppSettings settings, Action changed)
    {
        InitializeComponent();
        _s = settings;
        _changed = changed;

        foreach (var (name, hex) in AppSettings.Presets)
        {
            var swatch = new Button
            {
                Width = 44, Height = 32, Margin = new Thickness(0, 0, 8, 8), ToolTip = name,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
            };
            swatch.Click += (_, _) => HexBox.Text = hex;
            Swatches.Children.Add(swatch);
        }

        StyleBox.ItemsSource = new[] { "Bars", "Ring", "Wave" };
        ClockStyleBox.ItemsSource = new[] { "Stacked (big time + date)", "Minimal (time only)", "Mono (with seconds)" };
        ClockCornerBox.ItemsSource = Positions;
        CornerBox.ItemsSource = Positions;
        MonitorsBox.ItemsSource = new[] { "Main monitor only", "All monitors" };

        StyleBox.SelectedIndex = (int)_s.Style;
        HexBox.Text = _s.BarColor;
        BarCountSlider.Value = _s.BarCount;
        HeightSlider.Value = _s.HeightPercent;
        SensitivitySlider.Value = _s.Sensitivity;
        ShowClockBox.IsChecked = _s.ShowClock;
        ClockStyleBox.SelectedIndex = (int)_s.ClockStyle;
        ClockCornerBox.SelectedIndex = (int)_s.ClockCorner;
        Use24hBox.IsChecked = _s.Use24Hour;
        ShowNowPlayingBox.IsChecked = _s.ShowNowPlaying;
        CornerBox.SelectedIndex = (int)_s.NowPlayingCorner;
        MonitorsBox.SelectedIndex = (int)_s.Monitors;
        AutostartBox.IsChecked = _s.StartWithWindows;
        AutoPauseBox.IsChecked = _s.AutoPauseFullscreen;
        PausedBox.IsChecked = _s.Paused;
        UpdateLabels();

        StyleBox.SelectionChanged += (_, _) => Set(() => _s.Style = (VisualizerStyle)Math.Max(0, StyleBox.SelectedIndex));
        HexBox.TextChanged += (_, _) =>
        {
            var t = HexBox.Text.Trim();
            if (!t.StartsWith('#')) t = "#" + t;
            if (AppSettings.IsHexColor(t)) Set(() => _s.BarColor = t.ToUpperInvariant());
        };
        BarCountSlider.ValueChanged += (_, e) => Set(() => _s.BarCount = (int)e.NewValue);
        HeightSlider.ValueChanged += (_, e) => Set(() => _s.HeightPercent = Math.Round(e.NewValue));
        SensitivitySlider.ValueChanged += (_, e) => Set(() => _s.Sensitivity = Math.Round(e.NewValue, 2));
        ShowClockBox.Click += (_, _) => Set(() => _s.ShowClock = ShowClockBox.IsChecked == true);
        ClockStyleBox.SelectionChanged += (_, _) => Set(() => _s.ClockStyle = (ClockStyle)Math.Max(0, ClockStyleBox.SelectedIndex));
        ClockCornerBox.SelectionChanged += (_, _) => Set(() => _s.ClockCorner = (Corner)Math.Max(0, ClockCornerBox.SelectedIndex));
        Use24hBox.Click += (_, _) => Set(() => _s.Use24Hour = Use24hBox.IsChecked == true);
        ShowNowPlayingBox.Click += (_, _) => Set(() => _s.ShowNowPlaying = ShowNowPlayingBox.IsChecked == true);
        CornerBox.SelectionChanged += (_, _) => Set(() => _s.NowPlayingCorner = (Corner)Math.Max(0, CornerBox.SelectedIndex));
        MonitorsBox.SelectionChanged += (_, _) => Set(() => _s.Monitors = (MonitorMode)Math.Max(0, MonitorsBox.SelectedIndex));
        AutostartBox.Click += (_, _) => Set(() => _s.StartWithWindows = AutostartBox.IsChecked == true);
        AutoPauseBox.Click += (_, _) => Set(() => _s.AutoPauseFullscreen = AutoPauseBox.IsChecked == true);
        PausedBox.Click += (_, _) => Set(() => _s.Paused = PausedBox.IsChecked == true);
        _loading = false;
    }

    /// <summary>Keeps the checkbox in step when pausing from the tray.</summary>
    public void SyncPaused(bool paused) => PausedBox.IsChecked = paused;

    void Set(Action change)
    {
        if (_loading) return;
        change();
        UpdateLabels();
        _changed();
    }

    void UpdateLabels()
    {
        bool ring = _s.Style == VisualizerStyle.Ring;
        BarCountLabel.Text = ring ? $"Spokes per side: {_s.BarCount}" : $"Bands: {_s.BarCount}";
        HeightLabel.Text = ring ? $"Ring size: {_s.HeightPercent:0}%" : $"Height: {_s.HeightPercent:0}% of the screen";
        SensitivityLabel.Text = $"Sensitivity: {_s.Sensitivity:0.0}×";
        bool clock = _s.ShowClock;
        ClockStyleBox.IsEnabled = ClockCornerBox.IsEnabled = Use24hBox.IsEnabled = clock;
        CornerBox.IsEnabled = _s.ShowNowPlaying;
    }
}
