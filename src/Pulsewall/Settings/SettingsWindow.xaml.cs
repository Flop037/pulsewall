using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pulsewall.Core;
using Pulsewall.Widgets;
using Pulsewall.Render;
using WinForms = System.Windows.Forms;

namespace Pulsewall.Settings;

/// <summary>
/// Edits the shared settings object live; the controller applies and saves.
/// A preview at the top plays a made-up signal so every change can be seen without music.
/// </summary>
public partial class SettingsWindow : Window
{
    static readonly string[] Pages = ["Visualizer", "Colours", "Background", "Widgets", "Layout & screens", "General"];

    readonly AppSettings _s;
    readonly Action _changed;
    readonly DispatcherTimer _demo = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    readonly DateTime _demoStart = DateTime.Now;
    float[] _demoLevels = [], _demoPeaks = [];
    bool _loading = true;

    public SettingsWindow(AppSettings settings, Action changed)
    {
        InitializeComponent();
        _s = settings;
        _changed = changed;
        QuitButton.Click += (_, _) => Application.Current.Shutdown();

        Nav.ItemsSource = Pages;
        Nav.SelectionChanged += (_, _) => ShowPage(Nav.SelectedIndex);
        Nav.SelectedIndex = 0;

        PreviewRoot.SizeChanged += (_, _) =>
        {
            PreviewClip.Rect = new Rect(0, 0, PreviewRoot.ActualWidth, PreviewRoot.ActualHeight);
            LayoutPreview();
        };
        _demo.Tick += (_, _) => DemoFrame();
        // The live preview only animates while you're using this window. Left open behind other
        // windows (or minimized) it would keep drawing 30 times a second for nobody.
        Loaded += (_, _) => { DemoFrame(); SetPreviewRunning(IsActive); };
        Activated += (_, _) => SetPreviewRunning(true);
        Deactivated += (_, _) => SetPreviewRunning(false);
        StateChanged += (_, _) => SetPreviewRunning(WindowState != WindowState.Minimized && IsActive);
        Closed += (_, _) => SetPreviewRunning(false);

        WireControls();
        Reload();
    }

    // ---------------- Pages ----------------

    void ShowPage(int index)
    {
        FrameworkElement[] pages = [PageVisualizer, PageColours, PageBackground, PageWidgets, PageLayout, PageGeneral];
        for (int i = 0; i < pages.Length; i++) pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        if (index == 4) BuildLayoutPage();
    }

    /// <summary>Reads every value from the settings (also used when a tray switch changes one).</summary>
    public void Reload()
    {
        _loading = true;
        BuildStyleChoices();
        BuildPaletteChoices();
        Choices(BackgroundChoices, ["Animated backdrop", "Windows wallpaper"], (int)_s.Background, i => _s.Background = (BackgroundMode)i);
        Choices(BackdropChoices, ["Glow", "Aurora", "Gradient", "Dust", "Solid"], (int)_s.BackdropStyle, i => _s.BackdropStyle = (BackdropStyle)i);
        Choices(ThemeChoices, ["Dark", "Bright"], (int)_s.Theme, i => _s.Theme = (AppTheme)i);
        Choices(ClockChoices, ["Stacked", "Minimal", "Mono"], (int)_s.ClockStyle, i => _s.ClockStyle = (ClockStyle)i);

        BarCountSlider.Value = _s.BarCount;
        HeightSlider.Value = _s.HeightPercent;
        SpacingSlider.Value = _s.Spacing;
        SensitivitySlider.Value = _s.Sensitivity;
        MirrorBox.IsChecked = _s.Mirror;
        PeaksBox.IsChecked = _s.ShowPeaks;
        GlowBox.IsChecked = _s.Glow;
        Choices(ColourTargetChoices, ["Visualizer", "Background"], _editBackdrop ? 1 : 0, i =>
        {
            _editBackdrop = i == 1;
            _chip = 0;
            BuildColourEditor();
        });
        BuildColourEditor();
        MotionSlider.Value = _s.BackdropMotion;
        ReactsBox.IsChecked = _s.BackdropReacts;
        ShowClockBox.IsChecked = _s.ShowClock;
        Use24hBox.IsChecked = _s.Use24Hour;
        ShowNowPlayingBox.IsChecked = _s.ShowNowPlaying;
        AutostartBox.IsChecked = _s.StartWithWindows;
        AutoPauseBox.IsChecked = _s.AutoPauseFullscreen;
        PausedBox.IsChecked = _s.Paused;
        BuildExtrasPage();
        BuildScaleRows();
        _loading = false;
        Refresh();
    }

    // ---------------- Sizes ----------------

    /// <summary>"Size" slider, 50–200%.</summary>
    FrameworkElement ScaleSlider(double value, Action<double> apply)
    {
        var label = new TextBlock { Text = $"Size {value * 100:0}%", Width = 80, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider { Minimum = 0.5, Maximum = 2, Value = value, Width = 140, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        slider.ValueChanged += (_, e) =>
        {
            double v = Math.Round(e.NewValue / 0.05) * 0.05;
            label.Text = $"Size {v * 100:0}%";
            Set(() => apply(Math.Round(v, 2)));
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { label, slider } };
    }

    void BuildScaleRows()
    {
        ClockScaleRow.Children.Clear();
        ClockScaleRow.Children.Add(ScaleSlider(_s.ClockScale, v => _s.ClockScale = v));
        CardScaleRow.Children.Clear();
        CardScaleRow.Children.Add(ScaleSlider(_s.CardScale, v => _s.CardScale = v));
    }

    // ---------------- Connected widgets ----------------

    FrameworkElement Hint(string text) => new TextBlock { Text = text, Opacity = 0.6, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>The launcher's apps as icons (click to remove), plus a searchable list of installed apps to add.</summary>
    FrameworkElement BuildLauncherEditor(WidgetItem item)
    {
        var root = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var chosen = new WrapPanel();
        foreach (var app in item.Apps)
        {
            var icon = AppCatalog.Icon(app.Target, 64);
            var b = new Button
            {
                ToolTip = $"{app.Name}: click to remove", Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(4),
                Content = icon != null ? new Image { Source = icon, Width = 32, Height = 32 } : new TextBlock { Text = app.Name, Margin = new Thickness(6, 4, 6, 4) },
            };
            b.Click += (_, _) => { Set(() => item.Apps.Remove(app)); BuildExtrasList(); };
            chosen.Children.Add(b);
        }
        if (item.Apps.Count == 0) chosen.Children.Add(new TextBlock { Text = "No apps yet.", Opacity = 0.6, Margin = new Thickness(0, 0, 0, 6) });
        root.Children.Add(chosen);

        var card = new CheckBox { Content = "Card behind the icons", IsChecked = item.Card, Margin = new Thickness(0, 2, 0, 8) };
        card.Click += (_, _) => Set(() => item.Card = card.IsChecked == true);
        root.Children.Add(card);

        var search = new TextBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Search your apps" };
        var results = new ListBox { Height = 180, Width = 360, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        void Fill()
        {
            var q = search.Text.Trim();
            results.ItemsSource = AppCatalog.All()
                .Where(a => q.Length == 0 || a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                .Where(a => !item.Apps.Any(x => x.Target == a.Target))
                .Take(200).ToList();
        }
        results.DisplayMemberPath = nameof(LaunchApp.Name);
        results.MouseDoubleClick += (_, _) => AddSelected();
        results.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) AddSelected(); };
        void AddSelected()
        {
            if (results.SelectedItem is not LaunchApp app || item.Apps.Count >= 16) return;
            Set(() => item.Apps.Add(app));
            BuildExtrasList();
        }
        search.TextChanged += (_, _) => Fill();
        var add = new Button { Content = "Add app", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        add.Click += (_, _) => AddSelected();
        var browse = new Button { Content = "Browse for a program…", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        browse.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Programs and shortcuts|*.exe;*.lnk" };
            if (dlg.ShowDialog(this) != true || item.Apps.Count >= 16) return;
            Set(() => item.Apps.Add(new LaunchApp(System.IO.Path.GetFileNameWithoutExtension(dlg.FileName), dlg.FileName)));
            BuildExtrasList();
        };
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { search, add, browse } });
        root.Children.Add(results);
        root.Children.Add(Hint("Type to search, then double-click an app to add it (up to 16). Click an icon above to remove it. On the desktop, click an icon to open the app."));
        // Listing apps takes a moment the first time, so do it after the page has drawn.
        Dispatcher.InvokeAsync(Fill, System.Windows.Threading.DispatcherPriority.Background);
        return root;
    }

    FrameworkElement BuildEventsEditor(WidgetItem item)
    {
        var root = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var box = new PasswordBox { Width = 420, HorizontalAlignment = HorizontalAlignment.Left, Password = item.Url };
        var status = new TextBlock { Opacity = 0.75, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        void Check() => status.Text = item.Url.Length == 0 ? "" : Feeds.CalendarUrl(item.Url) != null ? "✓ Link saved" : "That doesn't look like an https or webcal link";
        box.PasswordChanged += (_, _) => { Set(() => item.Url = box.Password.Trim()); Check(); };
        Check();
        root.Children.Add(new TextBlock { Text = "Calendar's iCal link (.ics)", Opacity = 0.85, Margin = new Thickness(0, 0, 0, 4) });
        root.Children.Add(box);
        root.Children.Add(status);
        root.Children.Add(Hint("Google Calendar: open calendar.google.com on a computer → Settings → your calendar → \"Integrate calendar\" → copy \"Secret address in iCal format\". " +
                               "Outlook: Settings → Calendar → Shared calendars → Publish a calendar → ICS link. Apple iCloud: share the calendar as Public and copy the link. " +
                               "The link is like a password: it stays only on this PC and is hidden here. Pulsewall reads it every 15 minutes and never changes your calendar."));
        return root;
    }

    FrameworkElement BuildWeatherEditor(WidgetItem item)
    {
        var root = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var city = new TextBox { Width = 220, Text = item.Place.Split(',')[0] };
        var find = new Button { Content = "Find", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 4, 14, 4) };
        var status = new TextBlock { Opacity = 0.75, FontSize = 12, Margin = new Thickness(0, 4, 0, 0), Text = item.Place.Length > 0 ? $"Showing: {item.Place}" : "" };
        async void Find()
        {
            if (string.IsNullOrWhiteSpace(city.Text)) return;
            find.IsEnabled = false;
            status.Text = "Looking…";
            try
            {
                var place = await Feeds.FindPlaceAsync(city.Text);
                if (place == null) { status.Text = "No place found with that name"; return; }
                Set(() => { item.Place = place.Name; item.Latitude = place.Latitude; item.Longitude = place.Longitude; });
                status.Text = $"Showing: {place.Name}";
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException)
            {
                status.Text = "Can't reach the weather service right now";
            }
            finally { find.IsEnabled = true; }
        }
        find.Click += (_, _) => Find();
        city.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Find(); };
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { city, find } });
        root.Children.Add(status);
        root.Children.Add(Hint("Weather from Open-Meteo (free, no account). Only the city name and its map position are sent to it; it refreshes every 30 minutes."));
        return root;
    }

    // ---------------- Widget builder ----------------

    static readonly (string Label, Func<WidgetBlock> Make)[] BlockPresets =
    [
        ("Text", () => new WidgetBlock { Text = "Your text", Size = 18 }),
        ("Time", () => new WidgetBlock { Text = "{time}", Size = 56, Font = BlockFont.Light }),
        ("Date", () => new WidgetBlock { Text = "{weekday}, {date}", Size = 16 }),
        ("Greeting", () => new WidgetBlock { Text = "{greeting}", Size = 16, Color = "accent" }),
        ("Song", () => new WidgetBlock { Text = "{song} · {artist}", Size = 16 }),
        ("CPU & RAM", () => new WidgetBlock { Text = "CPU {cpu}   RAM {ram}", Size = 14, Font = BlockFont.Mono }),
        ("Battery", () => new WidgetBlock { Text = "Battery {battery}", Size = 14 }),
        ("Image", () => new WidgetBlock { Kind = BlockKind.Image, Size = 30 }),
        ("Line", () => new WidgetBlock { Kind = BlockKind.Line }),
        ("Space", () => new WidgetBlock { Kind = BlockKind.Space, Size = 12 }),
    ];

    /// <summary>Editor for a custom widget: its blocks top to bottom, plus card and alignment.</summary>
    FrameworkElement BuildCustomEditor(WidgetItem item)
    {
        var root = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };

        var options = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var card = new CheckBox { Content = "Card behind it", IsChecked = item.Card, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        card.Click += (_, _) => Set(() => item.Card = card.IsChecked == true);
        options.Children.Add(card);
        var align = new WrapPanel();
        Choices(align, ["Left", "Centre", "Right"], (int)item.Align, i => item.Align = (BlockAlign)i);
        options.Children.Add(align);
        root.Children.Add(options);

        for (int i = 0; i < item.Blocks.Count; i++)
            root.Children.Add(BlockRow(item, item.Blocks[i], i));

        var add = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        add.Children.Add(new TextBlock { Text = "Add:", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 8) });
        foreach (var (label, make) in BlockPresets)
        {
            var b = new Button { Content = label, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) =>
            {
                if (item.Blocks.Count >= 20) return;
                Set(() => item.Blocks.Add(make()));
                BuildExtrasList();
            };
            add.Children.Add(b);
        }
        root.Children.Add(add);
        root.Children.Add(new TextBlock
        {
            Text = "In text you can use: " + string.Join("  ", WidgetText.Tokens.Select(t => t.Token)),
            Opacity = 0.55, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
            ToolTip = string.Join("\n", WidgetText.Tokens.Select(t => $"{t.Token}  {t.Meaning}")),
        });
        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Child = root,
        };
    }

    FrameworkElement BlockRow(WidgetItem item, WidgetBlock block, int index)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        Button Small(string text, string tip, Action act)
        {
            var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            b.Click += (_, _) => { Set(act); BuildExtrasList(); };
            return b;
        }
        row.Children.Add(Small("↑", "Move up", () => { if (index > 0) (item.Blocks[index - 1], item.Blocks[index]) = (item.Blocks[index], item.Blocks[index - 1]); }));
        row.Children.Add(Small("↓", "Move down", () => { if (index < item.Blocks.Count - 1) (item.Blocks[index + 1], item.Blocks[index]) = (item.Blocks[index], item.Blocks[index + 1]); }));
        row.Children.Add(Small("✕", "Remove this block", () => item.Blocks.RemoveAt(index)));

        switch (block.Kind)
        {
            case BlockKind.Text:
            {
                var text = new TextBox { Text = block.Text, Width = 220, MaxLength = 200, Margin = new Thickness(4, 0, 6, 0) };
                text.TextChanged += (_, _) => Set(() => block.Text = text.Text);
                row.Children.Add(text);
                row.Children.Add(SizeBox(block, 8, 160));
                var font = new ComboBox { ItemsSource = Enum.GetNames<BlockFont>(), SelectedIndex = (int)block.Font, Width = 90, Margin = new Thickness(0, 0, 6, 0) };
                font.SelectionChanged += (_, _) => Set(() => block.Font = (BlockFont)Math.Max(0, font.SelectedIndex));
                row.Children.Add(font);
                row.Children.Add(ColourBox(block));
                break;
            }
            case BlockKind.Image:
            {
                var pick = new Button
                {
                    Content = block.Path.Length > 0 ? System.IO.Path.GetFileName(block.Path) : "Choose image…",
                    Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(4, 0, 6, 0), MaxWidth = 220,
                };
                pick.Click += (_, _) =>
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp" };
                    if (dlg.ShowDialog(this) != true) return;
                    Set(() => block.Path = dlg.FileName);
                    BuildExtrasList();
                };
                row.Children.Add(pick);
                row.Children.Add(new TextBlock { Text = "Size", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
                row.Children.Add(SizeBox(block, 8, 100));
                break;
            }
            case BlockKind.Line:
                row.Children.Add(new TextBlock { Text = "Line", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) });
                row.Children.Add(ColourBox(block));
                break;
            case BlockKind.Space:
                row.Children.Add(new TextBlock { Text = "Space", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) });
                row.Children.Add(SizeBox(block, 2, 80));
                break;
        }
        return row;
    }

    FrameworkElement SizeBox(WidgetBlock block, double min, double max)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = block.Size, Width = 110, Margin = new Thickness(0, 0, 6, 0), ToolTip = $"Size: {block.Size:0}", VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) => { slider.ToolTip = $"Size: {e.NewValue:0}"; Set(() => block.Size = Math.Round(e.NewValue)); };
        return slider;
    }

    /// <summary>Text colour: the theme's, the visualizer's first colour, or any hex.</summary>
    /// <summary>
    /// Text colour: a swatch that opens a pop-up with "Default" (the theme's text colour), "Accent"
    /// (the visualizer's first colour) and the full colour picker for anything else.
    /// </summary>
    FrameworkElement ColourBox(WidgetBlock block)
    {
        var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
                                  BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)) };
        var label = new TextBlock { Margin = new Thickness(8, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Padding = new Thickness(6, 3, 8, 3), ToolTip = "Text colour",
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { swatch, label } },
        };

        void Show()
        {
            var (color, name) = block.Color switch
            {
                "" => (_s.Theme == AppTheme.Dark ? Colors.White : Color.FromRgb(0x1C, 0x1B, 0x22), "Default"),
                "accent" => (Palettes.Parse(_s.Colors)[0], "Accent"),
                var hex => ((Color)ColorConverter.ConvertFromString(hex), "Custom"),
            };
            swatch.Background = new SolidColorBrush(color);
            label.Text = name;
        }
        Show();

        var picker = new ColorPicker();
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            StaysOpen = false, AllowsTransparency = true,
        };
        Button Choice(string text, string value)
        {
            var b = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) => { Set(() => block.Color = value); Show(); popup.IsOpen = false; };
            return b;
        }
        picker.ColorChanged += c =>
        {
            Set(() => block.Color = $"#{c.R:X2}{c.G:X2}{c.B:X2}");
            Show();
        };
        popup.Child = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x26)), CornerRadius = new CornerRadius(10),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            Padding = new Thickness(14), Margin = new Thickness(0, 4, 0, 0),
            Child = new StackPanel
            {
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12),
                                     Children = { Choice("Default", ""), Choice("Accent", "accent") } },
                    picker,
                },
            },
        };
        button.Click += (_, _) =>
        {
            if (block.Color.StartsWith('#')) picker.Color = (Color)ColorConverter.ConvertFromString(block.Color);
            popup.IsOpen = true;
        };
        return new Grid { Children = { button, popup } };
    }

    // ---------------- Extra widgets ----------------

    void BuildExtrasPage()
    {
        AddWidgetButtons.Children.Clear();
        foreach (var kind in Enum.GetValues<WidgetKind>())
        {
            var b = new Button { Content = "+ " + WidgetItem.NameOf(kind), Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 6, 12, 6) };
            b.Click += (_, _) =>
            {
                var item = new WidgetItem { Kind = kind };
                if (kind == WidgetKind.Countdown) { item.Text = "New Year"; item.Target = new DateTime(DateTime.Now.Year + 1, 1, 1); }
                if (kind == WidgetKind.Custom)
                {
                    // A starting point to change: greeting, big time, date.
                    item.Blocks =
                    [
                        new() { Text = "{greeting}", Size = 16, Color = "accent" },
                        new() { Text = "{time}", Size = 56, Font = BlockFont.Light },
                        new() { Text = "{weekday}, {date}", Size = 15 },
                    ];
                }
                Set(() => _s.Extras.Add(item));
                BuildExtrasList();
            };
            AddWidgetButtons.Children.Add(b);
        }
        BuildExtrasList();
    }

    void BuildExtrasList()
    {
        ExtrasList.Children.Clear();
        if (_s.Extras.Count == 0)
        {
            ExtrasList.Children.Add(new TextBlock { Text = "None yet. Add one above, then move it on the Layout page.", Opacity = 0.6 });
            return;
        }
        foreach (var item in _s.Extras)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            var head = new DockPanel { LastChildFill = true };
            var remove = new Button { Content = "Remove", Padding = new Thickness(10, 3, 10, 3) };
            remove.Click += (_, _) => { Set(() => _s.Extras.Remove(item)); BuildExtrasList(); };
            DockPanel.SetDock(remove, Dock.Right);
            head.Children.Add(remove);
            var size = ScaleSlider(item.Scale, v => item.Scale = v);
            DockPanel.SetDock(size, Dock.Right);
            head.Children.Add(size);
            head.Children.Add(new TextBlock { Text = WidgetItem.NameOf(item.Kind), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(head);

            if (item.Kind == WidgetKind.Launcher) row.Children.Add(BuildLauncherEditor(item));
            if (item.Kind == WidgetKind.Events) row.Children.Add(BuildEventsEditor(item));
            if (item.Kind == WidgetKind.Weather) row.Children.Add(BuildWeatherEditor(item));

            if (item.Kind == WidgetKind.Note)
            {
                var box = new TextBox { Text = item.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60, MaxLength = 400, Margin = new Thickness(0, 6, 0, 0) };
                box.TextChanged += (_, _) => Set(() => item.Text = box.Text);
                row.Children.Add(box);
            }
            else if (item.Kind == WidgetKind.Countdown)
            {
                var line = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                var title = new TextBox { Text = item.Text, Width = 170, MaxLength = 30, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Title" };
                var date = new DatePicker { SelectedDate = item.Target?.Date, Width = 150, Margin = new Thickness(0, 0, 8, 0) };
                var time = new TextBox { Text = (item.Target ?? DateTime.Today).ToString("HH:mm"), Width = 70, MaxLength = 5, ToolTip = "Time, like 18:30" };
                void Save() => Set(() =>
                {
                    item.Text = title.Text;
                    var day = date.SelectedDate ?? DateTime.Today;
                    var t = TimeSpan.TryParse(time.Text, out var parsed) && parsed < TimeSpan.FromDays(1) ? parsed : TimeSpan.Zero;
                    item.Target = day.Date + t;
                });
                title.TextChanged += (_, _) => Save();
                date.SelectedDateChanged += (_, _) => Save();
                time.LostFocus += (_, _) => Save();
                line.Children.Add(title);
                line.Children.Add(date);
                line.Children.Add(time);
                row.Children.Add(line);
            }
            else if (item.Kind == WidgetKind.Custom)
            {
                row.Children.Add(BuildCustomEditor(item));
            }
            ExtrasList.Children.Add(row);
        }
    }

    void WireControls()
    {
        BarCountSlider.ValueChanged += (_, e) => Set(() => _s.BarCount = (int)e.NewValue);
        HeightSlider.ValueChanged += (_, e) => Set(() => _s.HeightPercent = Math.Round(e.NewValue));
        SpacingSlider.ValueChanged += (_, e) => Set(() => _s.Spacing = Math.Round(e.NewValue, 2));
        SensitivitySlider.ValueChanged += (_, e) => Set(() => _s.Sensitivity = Math.Round(e.NewValue, 2));
        MirrorBox.Click += (_, _) => Set(() => _s.Mirror = MirrorBox.IsChecked == true);
        PeaksBox.Click += (_, _) => Set(() => _s.ShowPeaks = PeaksBox.IsChecked == true);
        GlowBox.Click += (_, _) => Set(() => _s.Glow = GlowBox.IsChecked == true);

        HexBox.TextChanged += (_, _) =>
        {
            if (_loading || Hex(HexBox.Text) is not { } c) return;
            SetColour(c, movePicker: true);
        };
        Picker.ColorChanged += c => SetColour($"#{c.R:X2}{c.G:X2}{c.B:X2}", movePicker: false);
        AddColourButton.Click += (_, _) =>
        {
            var list = EditedColours;
            if (list.Count >= Palette.MaxColors) return;
            // A new colour starts halfway between the last one and the first, so it fits the set.
            var parsed = Palettes.Parse(list);
            var c = Palettes.Lerp(parsed[^1], parsed[0], 0.5);
            Set(() => list.Add($"#{c.R:X2}{c.G:X2}{c.B:X2}"), rebuildPalettes: true);
            _chip = list.Count - 1;
            BuildColourEditor();
        };
        RemoveColourButton.Click += (_, _) =>
        {
            var list = EditedColours;
            if (list.Count <= 1) return;
            Set(() => list.RemoveAt(Math.Min(_chip, list.Count - 1)), rebuildPalettes: true);
            _chip = Math.Max(0, _chip - 1);
            BuildColourEditor();
        };
        MatchColoursButton.Click += (_, _) =>
        {
            Set(() =>
            {
                if (_editBackdrop) _s.BackdropColors = [.. _s.Colors];
                else _s.Colors = [.. _s.BackdropColors];
            }, rebuildPalettes: true);
            _chip = 0;
            BuildColourEditor();
        };
        SavePaletteButton.Click += (_, _) => Set(() =>
        {
            var name = string.IsNullOrWhiteSpace(PaletteNameBox.Text) ? "My palette" : PaletteNameBox.Text.Trim();
            _s.CustomPalettes.RemoveAll(p => p.Name == name);
            _s.CustomPalettes.Add(new Palette(name, [.. EditedColours]));
        }, rebuildPalettes: true);

        MotionSlider.ValueChanged += (_, e) => Set(() => _s.BackdropMotion = Math.Round(e.NewValue, 2));
        ReactsBox.Click += (_, _) => Set(() => _s.BackdropReacts = ReactsBox.IsChecked == true);

        ShowClockBox.Click += (_, _) => Set(() => _s.ShowClock = ShowClockBox.IsChecked == true);
        Use24hBox.Click += (_, _) => Set(() => _s.Use24Hour = Use24hBox.IsChecked == true);
        ShowNowPlayingBox.Click += (_, _) => Set(() => _s.ShowNowPlaying = ShowNowPlayingBox.IsChecked == true);

        AutostartBox.Click += (_, _) => Set(() => _s.StartWithWindows = AutostartBox.IsChecked == true);
        AutoPauseBox.Click += (_, _) => Set(() => _s.AutoPauseFullscreen = AutoPauseBox.IsChecked == true);
        PausedBox.Click += (_, _) => Set(() => _s.Paused = PausedBox.IsChecked == true);

        SaveLayoutButton.Click += (_, _) =>
        {
            var name = string.IsNullOrWhiteSpace(LayoutNameBox.Text) ? "My layout" : LayoutNameBox.Text.Trim();
            Set(() =>
            {
                _s.Layouts.RemoveAll(l => l.Name == name); // same name replaces the old one
                _s.Layouts.Add(SavedLayout.Capture(name, _s));
            });
            BuildSavedLayouts();
        };
        ResetLayoutButton.Click += (_, _) => Set(() =>
        {
            _s.ClockPos = WidgetPos.FromCorner(Corner.TopRight);
            _s.CardPos = WidgetPos.FromCorner(Corner.TopLeft);
            _s.RingPos = new WidgetPos(0.5, 0.5);
            foreach (var e in _s.Extras) e.Pos = null; // Clamp stacks them down the left side again
        });
    }

    bool _editBackdrop;
    int _chip;

    /// <summary>The colour list the Colours page is editing: the visualizer's or the background's.</summary>
    List<string> EditedColours => _editBackdrop ? _s.BackdropColors : _s.Colors;

    /// <summary>Changes the selected colour chip.</summary>
    void SetColour(string hex, bool movePicker)
    {
        var list = EditedColours;
        int i = Math.Min(_chip, list.Count - 1);
        if (string.Equals(list[i], hex, StringComparison.OrdinalIgnoreCase)) return;
        Set(() => list[i] = hex, rebuildPalettes: true);
        // Set() may have replaced the list (Clamp); update chips and boxes without rebuilding the picker mid-drag.
        UpdateChips();
        bool was = _loading;
        _loading = true;
        if (movePicker) Picker.Color = (Color)ColorConverter.ConvertFromString(hex);
        else HexBox.Text = hex;
        _loading = was;
    }

    void BuildColourEditor()
    {
        bool was = _loading;
        _loading = true;
        MatchColoursButton.Content = _editBackdrop ? "Use the visualizer's colours" : "Use the background's colours";
        BuildPaletteChoices();
        var list = EditedColours;
        _chip = Math.Clamp(_chip, 0, list.Count - 1);
        UpdateChips();
        HexBox.Text = list[_chip];
        Picker.Color = (Color)ColorConverter.ConvertFromString(list[_chip]);
        AddColourButton.IsEnabled = list.Count < Palette.MaxColors;
        RemoveColourButton.IsEnabled = list.Count > 1;
        _loading = was;
    }

    void UpdateChips()
    {
        var list = EditedColours;
        ColourChips.Children.Clear();
        for (int i = 0; i < list.Count; i++)
        {
            int index = i;
            var chip = new ToggleButton
            {
                IsChecked = i == _chip, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(4), ToolTip = list[i],
                Content = new Border
                {
                    Width = 34, Height = 34, CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(list[i])),
                },
            };
            chip.Click += (_, _) => { _chip = index; BuildColourEditor(); };
            ColourChips.Children.Add(chip);
        }
    }

    static string? Hex(string text)
    {
        var t = text.Trim();
        if (!t.StartsWith('#')) t = "#" + t;
        return AppSettings.IsHexColor(t) ? t.ToUpperInvariant() : null;
    }

    void Set(Action change, bool rebuildPalettes = false)
    {
        if (_loading) return;
        change();
        _s.Clamp();
        if (rebuildPalettes)
        {
            _loading = true;
            BuildPaletteChoices();
            _loading = false;
        }
        Refresh();
        _changed();
    }

    /// <summary>Labels, enabled states and the preview after any change.</summary>
    void Refresh()
    {
        bool ring = _s.Style.IsCentred(), bars = _s.Style is VisualizerStyle.Bars or VisualizerStyle.Strings;
        BarCountLabel.Text = _s.Style == VisualizerStyle.Ring ? $"Spokes per side: {_s.BarCount}" : $"Bands: {_s.BarCount}";
        HeightLabel.Text = ring ? $"Size: {_s.HeightPercent:0}%" : $"Height: {_s.HeightPercent:0}% of the screen";
        SpacingLabel.Text = $"Spacing: {_s.Spacing * 100:0}%";
        SensitivityLabel.Text = $"Sensitivity: {_s.Sensitivity:0.0}×";
        MotionLabel.Text = "Movement: " + (_s.BackdropMotion < 0.05 ? "still" : _s.BackdropMotion < 0.7 ? "very calm" : _s.BackdropMotion < 1.4 ? "calm" : "lively");
        MirrorBox.IsEnabled = bars;
        PeaksBox.IsEnabled = _s.Style == VisualizerStyle.Bars;
        SpacingSlider.IsEnabled = _s.Style is not (VisualizerStyle.Wave or VisualizerStyle.Mountains or VisualizerStyle.Orb);
        bool animated = _s.Background == BackgroundMode.Animated;
        MotionSlider.IsEnabled = ReactsBox.IsEnabled = ThemeChoices.IsEnabled = BackdropChoices.IsEnabled = animated;
        ClockChoices.IsEnabled = Use24hBox.IsEnabled = _s.ShowClock;

        var look = VisualizerView.LookOf(_s);
        PreviewVisualizer.Apply(look);
        PreviewBackdrop.Apply(Palettes.Parse(_s.BackdropColors), _s.Theme, _s.BackdropMotion, _s.BackdropStyle);
        PreviewBackdrop.Visibility = animated ? Visibility.Visible : Visibility.Collapsed;
        PreviewWallpaper.Visibility = animated ? Visibility.Collapsed : Visibility.Visible;
        PreviewVisualizer.Visibility = _s.Paused ? Visibility.Hidden : Visibility.Visible;
        LayoutPreview();
        if (PageLayout.Visibility == Visibility.Visible && !_dragging) BuildLayoutPage();
    }

    // ---------------- Choice rows ----------------

    /// <summary>A row of buttons where exactly one is selected.</summary>
    void Choices(WrapPanel panel, string[] labels, int selected, Action<int> pick)
    {
        panel.Children.Clear();
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var b = new ToggleButton { Content = labels[i], IsChecked = i == selected, MinWidth = 96, Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 8) };
            b.Click += (_, _) =>
            {
                foreach (ToggleButton other in panel.Children) other.IsChecked = other == b;
                Set(() => pick(index));
            };
            panel.Children.Add(b);
        }
    }

    void BuildStyleChoices()
    {
        Choices(StyleChoices, ["Bars", "Ring", "Wave", "Orb", "Orbit", "Mountains", "Strings"], (int)_s.Style, i =>
        {
            _s.Style = (VisualizerStyle)i;
            Dispatcher.InvokeAsync(BuildShapeChoices);
        });
        BuildShapeChoices();
    }

    void BuildShapeChoices()
    {
        bool wasLoading = _loading;
        _loading = true;
        switch (_s.Style)
        {
            case VisualizerStyle.Ring:
                Choices(ShapeChoices, ["Spokes", "Dots", "Bloom"], (int)_s.RingShape, i => _s.RingShape = (RingShape)i);
                break;
            case VisualizerStyle.Wave:
                Choices(ShapeChoices, ["Filled", "Line", "Mirrored"], (int)_s.WaveShape, i => _s.WaveShape = (WaveShape)i);
                break;
            case VisualizerStyle.Bars:
                Choices(ShapeChoices, ["Rounded", "Square", "Blocks", "Lines", "Dots"], (int)_s.BarShape, i => _s.BarShape = (BarShape)i);
                break;
            default:
                ShapeChoices.Children.Clear();
                ShapeChoices.Children.Add(new TextBlock { Text = "This style has one shape. Try the colours, size and glow.", Opacity = 0.6 });
                break;
        }
        _loading = wasLoading;
    }

    void BuildPaletteChoices()
    {
        PaletteChoices.Children.Clear();
        var current = EditedColours;
        foreach (var p in AppSettings.Palettes.Concat(_s.CustomPalettes))
        {
            bool custom = !AppSettings.Palettes.Contains(p);
            var card = new ToggleButton
            {
                IsChecked = p.SameColors(current),
                Margin = new Thickness(0, 0, 10, 10),
                Padding = new Thickness(8),
                Content = new StackPanel
                {
                    Children =
                    {
                        new Border { Width = 120, Height = 40, CornerRadius = new CornerRadius(8), Background = Palettes.Horizontal(Palettes.Parse(p.Colors), 0xFF) },
                        new TextBlock { Text = p.Name, Margin = new Thickness(2, 6, 0, 0), FontSize = 12 },
                    },
                },
            };
            if (custom)
            {
                card.ToolTip = "Your palette. Right-click to delete it.";
                card.MouseRightButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    Set(() => _s.CustomPalettes.Remove(p), rebuildPalettes: true);
                };
            }
            card.Click += (_, _) =>
            {
                Set(() =>
                {
                    if (_editBackdrop) _s.BackdropColors = [.. p.Colors];
                    else _s.Colors = [.. p.Colors];
                });
                _chip = 0;
                BuildColourEditor();
            };
            PaletteChoices.Children.Add(card);
        }
    }

    // ---------------- Preview ----------------

    void LayoutPreview()
    {
        double w = PreviewRoot.ActualWidth, h = PreviewRoot.ActualHeight;
        if (w <= 0) return;
        if (_s.Style.IsCentred())
        {
            double d = h * 0.92;
            PreviewVisualizer.Width = PreviewVisualizer.Height = d;
            PreviewVisualizer.VerticalAlignment = VerticalAlignment.Center;
        }
        else
        {
            PreviewVisualizer.Width = double.NaN;
            bool mid = _s.MidStrip;
            PreviewVisualizer.Height = h * (mid ? 0.8 : 0.55);
            PreviewVisualizer.VerticalAlignment = mid ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        }
    }

    void SetPreviewRunning(bool running)
    {
        if (running) _demo.Start(); else _demo.Stop();
        PreviewBackdrop.SetRunning(running);
    }

    /// <summary>A made-up but music-like signal: a falling spectrum, drifting bumps and a kick drum.</summary>
    void DemoFrame()
    {
        int n = _s.BarCount;
        if (_demoLevels.Length != n)
        {
            _demoLevels = new float[n];
            _demoPeaks = new float[n];
        }
        double t = (DateTime.Now - _demoStart).TotalSeconds;
        double kick = Math.Pow(Math.Max(0, Math.Sin(t * Math.PI * 2 * 1.9)), 10);
        for (int i = 0; i < n; i++)
        {
            double f = n <= 1 ? 0 : (double)i / (n - 1);
            double env = 0.7 * Math.Pow(1 - f, 0.6) + 0.12;
            double wob = 0.5 + 0.5 * Math.Sin(t * 2.1 + f * 9) * Math.Sin(t * 0.7 + f * 3.3);
            double v = env * (0.4 + 0.6 * wob) + kick * Math.Pow(1 - f, 3) * 0.45;
            _demoLevels[i] = (float)Math.Clamp(v * Math.Min(_s.Sensitivity, 1.6), 0, 1);
            _demoPeaks[i] = Math.Max(_demoLevels[i], _demoPeaks[i] - 0.012f);
        }
        PreviewVisualizer.SetFrame(_demoLevels, _demoPeaks);
        if (_s.BackdropReacts) PreviewBackdrop.Pulse(kick);
    }

    // ---------------- Layout & screens ----------------

    bool _dragging;

    /// <summary>One button per saved layout: click to load it, right-click to delete it.</summary>
    void BuildSavedLayouts()
    {
        SavedLayouts.Children.Clear();
        if (_s.Layouts.Count == 0)
        {
            SavedLayouts.Children.Add(new TextBlock { Text = "None yet. Place your widgets, name the layout and save it.", Opacity = 0.6 });
            return;
        }
        foreach (var layout in _s.Layouts)
        {
            var b = new Button
            {
                Content = layout.Name, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(14, 6, 14, 6),
                ToolTip = "Click to use this layout. Right-click to delete it.",
            };
            b.Click += (_, _) => Set(() => layout.ApplyTo(_s));
            b.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                Set(() => _s.Layouts.Remove(layout));
                BuildSavedLayouts();
            };
            SavedLayouts.Children.Add(b);
        }
    }

    void BuildLayoutPage()
    {
        BuildSavedLayouts();
        BuildScreenMap();
        BuildCornerPickers();
        BuildLayoutCanvas();
    }

    static readonly string[,] SpotNames =
    {
        { "Top left", "Top centre", "Top right" },
        { "Middle left", "Centre", "Middle right" },
        { "Bottom left", "Bottom centre", "Bottom right" },
    };

    /// <summary>A 3×3 grid per widget: one click puts it in a corner, an edge middle or the centre.</summary>
    void BuildCornerPickers()
    {
        CornerPickers.Children.Clear();
        double bottom = _s.BottomRowY;
        if (_s.ShowClock) Add("Clock", _s.ClockPos!, bottom, p => _s.ClockPos = p);
        if (_s.ShowNowPlaying) Add("Now playing", _s.CardPos!, bottom, p => _s.CardPos = p);
        if (_s.Style.IsCentred()) Add(_s.Style.ToString(), _s.RingPos!, 0.95, p => _s.RingPos = p,
            col => col switch { 0 => 0.25, 1 => 0.5, _ => 0.75 }, row => row switch { 0 => 0.3, 1 => 0.5, _ => 0.7 });
        foreach (var item in _s.Extras)
            Add(WidgetItem.NameOf(item.Kind), item.Pos!, bottom, p => item.Pos = p);
        if (CornerPickers.Children.Count == 0)
            CornerPickers.Children.Add(new TextBlock { Text = "Turn on the clock or the song card on the Widgets page to place them.", Opacity = 0.6 });

        void Add(string title, WidgetPos current, double bottomY, Action<WidgetPos> pick,
                 Func<int, double>? xOf = null, Func<int, double>? yOf = null)
        {
            var grid = new UniformGrid { Rows = 3, Columns = 3, Width = 132, Height = 84 };
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                {
                    var spot = xOf != null && yOf != null
                        ? new WidgetPos(xOf(c), yOf(r))
                        : WidgetPos.Preset(r, c, bottomY);
                    bool on = Math.Abs(spot.X - current.X) < 0.005 && Math.Abs(spot.Y - current.Y) < 0.005;
                    var b = new ToggleButton { IsChecked = on, Margin = new Thickness(2), Padding = new Thickness(0), ToolTip = SpotNames[r, c] };
                    b.Click += (_, _) => Set(() => pick(spot));
                    grid.Children.Add(b);
                }
            CornerPickers.Children.Add(new StackPanel
            {
                Margin = new Thickness(0, 0, 28, 8),
                Children = { new TextBlock { Text = title, Margin = new Thickness(0, 0, 0, 6), Opacity = 0.85 }, grid },
            });
        }
    }

    static ScreenChoice.Screen Info(WinForms.Screen x) => new(x.DeviceName, x.Primary, x.Bounds.Left, x.Bounds.Top);

    static (WinForms.Screen[] All, List<int> Chosen) ScreensNow(AppSettings s)
    {
        var all = WinForms.Screen.AllScreens;
        var chosen = ScreenChoice.Select(all.Select(Info).ToList(), s.Screens, s.Monitors);
        return (all, chosen);
    }

    void BuildScreenMap()
    {
        ScreenMap.Children.Clear();
        var (all, chosen) = ScreensNow(_s);
        if (all.Length == 0) return;
        int left = all.Min(x => x.Bounds.Left), top = all.Min(x => x.Bounds.Top);
        int right = all.Max(x => x.Bounds.Right), bottom = all.Max(x => x.Bounds.Bottom);
        double k = Math.Min(560.0 / (right - left), 140.0 / (bottom - top));
        ScreenMap.Width = (right - left) * k;

        for (int i = 0; i < all.Length; i++)
        {
            var sc = all[i];
            int index = i;
            bool on = chosen.Contains(i);
            var box = new ToggleButton
            {
                IsChecked = on,
                Width = Math.Max(40, sc.Bounds.Width * k - 6),
                Height = Math.Max(30, sc.Bounds.Height * k - 6),
                Content = new TextBlock
                {
                    TextAlignment = TextAlignment.Center,
                    Text = $"{i + 1}{(sc.Primary ? " · Main" : "")}\n{sc.Bounds.Width}×{sc.Bounds.Height}",
                    FontSize = 11,
                },
                ToolTip = on ? "Pulsewall is on this screen. Click to remove it." : "Click to show Pulsewall here.",
            };
            Canvas.SetLeft(box, (sc.Bounds.Left - left) * k + 3);
            Canvas.SetTop(box, (sc.Bounds.Top - top) * k + 3);
            box.Click += (_, _) => Set(() =>
            {
                // Turn the implicit choice into an explicit list, then flip this screen.
                var ids = chosen.Select(c => ScreenChoice.IdOf(Info(all[c]))).ToList();
                var id = ScreenChoice.IdOf(Info(sc));
                if (ids.Contains(id)) { if (ids.Count > 1) ids.Remove(id); }
                else ids.Add(id);
                _s.Screens = ids;
            });
            ScreenMap.Children.Add(box);
        }
    }

    /// <summary>A small copy of the first chosen screen with the widgets as draggable blocks.</summary>
    void BuildLayoutCanvas()
    {
        LayoutCanvas.Children.Clear();
        var (all, chosen) = ScreensNow(_s);
        if (all.Length == 0 || chosen.Count == 0) return;
        var screen = all[chosen.OrderByDescending(i => all[i].Primary).First()];
        double sw = screen.Bounds.Width, sh = screen.Bounds.Height;
        double k = 560 / sw;
        double cw = sw * k, ch = sh * k;
        double taskbar = Math.Max(0, screen.Bounds.Bottom - screen.WorkingArea.Bottom) * k;
        double usableH = ch - taskbar;
        LayoutCanvas.Width = cw;
        LayoutCanvas.Height = ch;
        double edge = 24 * k * (sw / 1920.0);

        var look = VisualizerView.LookOf(_s);
        var tint = new SolidColorBrush(Color.FromArgb(0x55, look.From.R, look.From.G, look.From.B));

        // Taskbar strip and, for Bars/Wave, where the visualizer sits (fixed at the bottom).
        AddRect(0, ch - taskbar, cw, taskbar, new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), "taskbar");
        if (!_s.Style.IsCentred())
        {
            double vh = ch * _s.StripShare;
            AddRect(0, _s.MidStrip ? (usableH - vh) / 2 : usableH - vh, cw, vh, tint, _s.Style.ToString().ToLowerInvariant());
        }
        else
        {
            double d = Math.Clamp(ch * _s.HeightPercent / 100 * 2, 160 * k, Math.Min(cw, usableH) * 0.9);
            var p = _s.RingPos!;
            double l = Math.Clamp(p.X * cw - d / 2, 0, cw - d), t = Math.Clamp(p.Y * usableH - d / 2, 0, usableH - d);
            AddChip(_s.Style.ToString(), l, t, d, d, tint, round: true, (nl, nt) =>
                _s.RingPos = new WidgetPos((nl + d / 2) / cw, (nt + d / 2) / usableH).Clamped());
        }

        if (_s.ShowNowPlaying)
        {
            double w = cw * 0.22 * _s.CardScale, h = ch * 0.105 * _s.CardScale;
            var (l, t) = _s.CardPos!.Place(w, h, cw, usableH, edge);
            AddChip("Now playing", l, t, w, h, new SolidColorBrush(Color.FromArgb(0x66, 0x30, 0x30, 0x38)), round: false,
                (nl, nt) => _s.CardPos = WidgetPos.FromPlacement(nl, nt, w, h, cw, usableH));
        }
        if (_s.ShowClock)
        {
            (double fw, double fh) = _s.ClockStyle switch
            {
                ClockStyle.Minimal => (0.13, 0.09),
                ClockStyle.Mono => (0.17, 0.09),
                _ => (0.2, 0.17),
            };
            double w = cw * fw * _s.ClockScale, h = ch * fh * _s.ClockScale;
            var (l, t) = _s.ClockPos!.Place(w, h, cw, usableH, edge);
            AddChip("Clock", l, t, w, h, new SolidColorBrush(Color.FromArgb(0x66, 0x50, 0x50, 0x5A)), round: false,
                (nl, nt) => _s.ClockPos = WidgetPos.FromPlacement(nl, nt, w, h, cw, usableH));
        }

        foreach (var item in _s.Extras)
        {
            (double fw, double fh) = item.Kind switch
            {
                WidgetKind.Calendar => (0.13, 0.2),
                WidgetKind.System => (0.13, 0.15),
                WidgetKind.Countdown => (0.14, 0.1),
                WidgetKind.Custom => (0.15, 0.13),
                WidgetKind.Player => (0.19, 0.1),
                WidgetKind.Launcher => (0.17, 0.07),
                WidgetKind.Events => (0.15, 0.2),
                WidgetKind.Weather => (0.13, 0.17),
                _ => (0.12, 0.08),
            };
            double w = cw * fw * item.Scale, h = ch * fh * item.Scale;
            var (l, t) = item.Pos!.Place(w, h, cw, usableH, edge);
            AddChip(item.Kind.ToString(), l, t, w, h, new SolidColorBrush(Color.FromArgb(0x66, 0x40, 0x40, 0x4A)), round: false,
                (nl, nt) => item.Pos = WidgetPos.FromPlacement(nl, nt, w, h, cw, usableH));
        }

        void AddRect(double l, double t, double w, double h, Brush fill, string label)
        {
            var r = new Border { Width = w, Height = Math.Max(0, h), Background = fill, IsHitTestVisible = false };
            if (h >= 14) r.Child = new TextBlock { Text = label, FontSize = 10, Opacity = 0.6, Margin = new Thickness(6, 2, 0, 0) };
            Canvas.SetLeft(r, l);
            Canvas.SetTop(r, t);
            LayoutCanvas.Children.Add(r);
        }

        void AddChip(string label, double l, double t, double w, double h, Brush fill, bool round, Action<double, double> moved)
        {
            var chip = new Border
            {
                Width = w, Height = h, Background = fill, Cursor = Cursors.SizeAll,
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xAA, 255, 255, 255)), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(round ? w / 2 : 6),
                Child = new TextBlock { Text = label, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                ToolTip = "Drag to move",
            };
            Canvas.SetLeft(chip, l);
            Canvas.SetTop(chip, t);
            Point grab = default;
            chip.MouseLeftButtonDown += (_, e) =>
            {
                grab = e.GetPosition(chip);
                _dragging = true;
                chip.CaptureMouse();
                e.Handled = true;
            };
            chip.MouseMove += (_, e) =>
            {
                if (!chip.IsMouseCaptured) return;
                var p = e.GetPosition(LayoutCanvas);
                double nl = Math.Clamp(p.X - grab.X, 0, Math.Max(0, cw - w));
                double nt = Math.Clamp(p.Y - grab.Y, 0, Math.Max(0, usableH - h));
                Canvas.SetLeft(chip, nl);
                Canvas.SetTop(chip, nt);
                Set(() => moved(nl, nt));
            };
            chip.MouseLeftButtonUp += (_, _) =>
            {
                chip.ReleaseMouseCapture();
                _dragging = false;
                BuildLayoutCanvas(); // snap to where the widget really ends up
            };
            LayoutCanvas.Children.Add(chip);
        }
    }
}
