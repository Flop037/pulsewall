using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulsewall.Core;

namespace Pulsewall.Settings;

/// <summary>Edits the shared settings object live; the controller applies and saves.</summary>
public partial class SettingsWindow : Window
{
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
                Tag = hex,
            };
            swatch.Click += (_, _) => { HexBox.Text = hex; };
            Swatches.Children.Add(swatch);
        }

        CornerBox.ItemsSource = new[] { "Top left", "Top right", "Bottom left", "Bottom right" };

        HexBox.Text = _s.BarColor;
        BarCountSlider.Value = _s.BarCount;
        HeightSlider.Value = _s.HeightPercent;
        SensitivitySlider.Value = _s.Sensitivity;
        ShowNowPlayingBox.IsChecked = _s.ShowNowPlaying;
        CornerBox.SelectedIndex = (int)_s.NowPlayingCorner;
        PausedBox.IsChecked = _s.Paused;
        UpdateLabels();

        HexBox.TextChanged += (_, _) =>
        {
            var t = HexBox.Text.Trim();
            if (!t.StartsWith('#')) t = "#" + t;
            if (AppSettings.IsHexColor(t)) { _s.BarColor = t.ToUpperInvariant(); Changed(); }
        };
        BarCountSlider.ValueChanged += (_, e) => { _s.BarCount = (int)e.NewValue; Changed(); };
        HeightSlider.ValueChanged += (_, e) => { _s.HeightPercent = Math.Round(e.NewValue); Changed(); };
        SensitivitySlider.ValueChanged += (_, e) => { _s.Sensitivity = Math.Round(e.NewValue, 2); Changed(); };
        ShowNowPlayingBox.Click += (_, _) => { _s.ShowNowPlaying = ShowNowPlayingBox.IsChecked == true; Changed(); };
        CornerBox.SelectionChanged += (_, _) => { _s.NowPlayingCorner = (Corner)Math.Max(0, CornerBox.SelectedIndex); Changed(); };
        PausedBox.Click += (_, _) => { _s.Paused = PausedBox.IsChecked == true; Changed(); };
        _loading = false;
    }

    /// <summary>Keeps the checkbox in step when pausing from the tray.</summary>
    public void SyncPaused(bool paused) => PausedBox.IsChecked = paused;

    void Changed()
    {
        if (_loading) return;
        UpdateLabels();
        _changed();
    }

    void UpdateLabels()
    {
        BarCountLabel.Text = $"Bars: {_s.BarCount}";
        HeightLabel.Text = $"Height: {_s.HeightPercent:0}% of the screen";
        SensitivityLabel.Text = $"Sensitivity: {_s.Sensitivity:0.0}×";
    }
}
