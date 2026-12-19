using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Pulsewall.Core;
using Pulsewall.Media;
using Pulsewall.Wallpaper;

namespace Pulsewall.Widgets;

/// <summary>
/// The music player widget: song, cover and previous / play-pause / next buttons.
/// The wallpaper itself sits under the desktop icons and never gets clicks, so the player is its own small
/// window kept at the very bottom of the window stack: above the wallpaper, below every app, and never
/// taking focus or showing in the taskbar or Alt+Tab.
/// </summary>
public sealed class PlayerWindow : Window
{
    const int WM_WINDOWPOSCHANGING = 0x0046;
    static readonly IntPtr HWND_BOTTOM = new(1);
    const uint SWP_NOSIZE = 0x0001;

    readonly Border _card = new() { CornerRadius = new CornerRadius(16), Padding = new Thickness(14) };
    readonly Border _coverFrame = new() { Width = 76, Height = 76, CornerRadius = new CornerRadius(10) };
    readonly Image _cover = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
    readonly TextBlock _artist = new() { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 8) };
    readonly Button _prev, _play, _next;
    Color _ink = Colors.White, _accent = Colors.OrangeRed;
    bool _dark = true;
    TrackInfo? _track;
    IntPtr _hwnd;

    public PlayerWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true; // small window, so the per-pixel alpha is cheap here
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Pulsewall player";

        _coverFrame.Clip = new RectangleGeometry(new Rect(0, 0, 76, 76), 10, 10);
        _coverFrame.Child = _cover;
        _prev = IconButton("\uE892", "Previous", MediaCommand.Previous, 34);
        _play = IconButton("\uE768", "Play / pause", MediaCommand.PlayPause, 42);
        _next = IconButton("\uE893", "Next", MediaCommand.Next, 34);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _prev, _play, _next } };
        var text = new StackPanel { Width = 230, Margin = new Thickness(14, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist, buttons } };
        _card.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _coverFrame, text } };
        Content = _card;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
            HwndSource.FromHwnd(_hwnd)?.AddHook(StayAtBottom);
            Native.SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOSIZE | 0x0002 /*NOMOVE*/ | Native.SWP_NOACTIVATE);
        };
    }

    /// <summary>Whenever Windows reorders windows, put this one back at the bottom.</summary>
    static IntPtr StayAtBottom(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & Native.SWP_NOZORDER) == 0)
            {
                pos.hwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        return IntPtr.Zero;
    }

    public void Apply(AppTheme theme, Color accent)
    {
        _dark = theme == AppTheme.Dark;
        _accent = accent;
        _ink = _dark ? Colors.White : Color.FromRgb(0x1C, 0x1B, 0x22);
        _card.Background = Brush(_dark ? Color.FromArgb(0xB0, 0x0E, 0x0F, 0x12) : Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF));
        _coverFrame.Background = Brush(Color.FromArgb(0x33, _ink.R, _ink.G, _ink.B));
        _title.Foreground = Brush(_ink);
        _artist.Foreground = Brush(Color.FromArgb(0xB0, _ink.R, _ink.G, _ink.B));
        foreach (var b in new[] { _prev, _next }) b.Foreground = Brush(Color.FromArgb(0xDD, _ink.R, _ink.G, _ink.B));
        _play.Foreground = Brush(Readable(accent));
        _play.Background = Brush(accent);
        SetTrack(_track);
    }

    public void SetTrack(TrackInfo? track)
    {
        _track = track;
        _title.Text = track?.Title ?? "Nothing playing";
        _artist.Text = track?.Artist ?? "Play something in Spotify, a browser or any player";
        _cover.Source = track?.Cover;
        ((TextBlock)_play.Content).Text = track?.IsPlaying == true ? "\uE769" : "\uE768";
        _prev.IsEnabled = _next.IsEnabled = _play.IsEnabled = track != null;
        _prev.Opacity = _next.Opacity = _play.Opacity = track != null ? 1 : 0.4;
    }

    /// <summary>Moves the window to a spot in screen pixels.</summary>
    public void MoveTo(int x, int y)
    {
        if (_hwnd != IntPtr.Zero)
            Native.SetWindowPos(_hwnd, HWND_BOTTOM, x, y, 0, 0, SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    Button IconButton(string glyph, string tip, MediaCommand command, double size)
    {
        var b = new Button
        {
            Width = size, Height = size, Margin = new Thickness(0, 0, 8, 0), ToolTip = tip, Cursor = Cursors.Hand,
            Focusable = false, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size * 0.42 },
            Template = RoundTemplate(),
        };
        b.Click += async (_, _) =>
        {
            if (NowPlayingService.Instance is { } service) await service.SendAsync(command);
        };
        return b;
    }

    /// <summary>A plain round button: no Windows chrome, slightly brighter on hover, smaller when pressed.</summary>
    static ControlTemplate RoundTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "Bg");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(100));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetValue(RenderTransformOriginProperty, new Point(0.5, 0.5));
        border.SetValue(RenderTransformProperty, new ScaleTransform(1, 1));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        t.VisualTree = border;
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(OpacityProperty, 0.85, "Bg"));
        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(RenderTransformProperty, new ScaleTransform(0.92, 0.92), "Bg"));
        t.Triggers.Add(hover);
        t.Triggers.Add(pressed);
        return t;
    }

    static Color Readable(Color bg) => 0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B > 150 ? Color.FromRgb(0x14, 0x14, 0x18) : Colors.White;

    static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPOS
    {
        public IntPtr hwnd, hwndInsertAfter;
        public int x, y, cx, cy;
        public uint flags;
    }
}
