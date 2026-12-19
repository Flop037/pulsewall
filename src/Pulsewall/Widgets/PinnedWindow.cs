using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Pulsewall.Wallpaper;

namespace Pulsewall.Widgets;

/// <summary>
/// Base for widgets that need clicks (music player, app launcher). The wallpaper sits under the desktop
/// icons and never gets clicks, so these are their own small windows kept at the very bottom of the window
/// stack: above the wallpaper, below every app, never taking focus, and not in the taskbar or Alt+Tab.
/// </summary>
public abstract class PinnedWindow : Window
{
    const int WM_WINDOWPOSCHANGING = 0x0046;
    static readonly IntPtr HWND_BOTTOM = new(1);
    const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002;

    protected readonly Border Card = new() { CornerRadius = new CornerRadius(16), Padding = new Thickness(14) };
    readonly ScaleTransform _scale = new(1, 1);
    IntPtr _hwnd;

    protected PinnedWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true; // small window, so the per-pixel alpha is cheap here
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Card.LayoutTransform = _scale;
        Content = Card;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
            HwndSource.FromHwnd(_hwnd)?.AddHook(StayAtBottom);
            Native.SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | Native.SWP_NOACTIVATE);
        };
    }

    /// <summary>Widget size, 0.5–2 (1 = normal).</summary>
    public void SetScale(double scale) => _scale.ScaleX = _scale.ScaleY = scale;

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

    /// <summary>Moves the window to a spot in screen pixels.</summary>
    public void MoveTo(int x, int y)
    {
        if (_hwnd != IntPtr.Zero)
            Native.SetWindowPos(_hwnd, HWND_BOTTOM, x, y, 0, 0, SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    protected static Color Readable(Color bg) =>
        0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B > 150 ? Color.FromRgb(0x14, 0x14, 0x18) : Colors.White;

    protected static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    protected static Color CardColor(bool dark) =>
        dark ? Color.FromArgb(0xB0, 0x0E, 0x0F, 0x12) : Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF);

    /// <summary>A plain button with no Windows chrome: slightly faded on hover, smaller when pressed.</summary>
    protected static ControlTemplate FlatTemplate(double radius)
    {
        var t = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "Bg");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetValue(RenderTransformOriginProperty, new Point(0.5, 0.5));
        border.SetValue(RenderTransformProperty, new ScaleTransform(1, 1));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        t.VisualTree = border;
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(OpacityProperty, 0.8, "Bg"));
        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(RenderTransformProperty, new ScaleTransform(0.92, 0.92), "Bg"));
        t.Triggers.Add(hover);
        t.Triggers.Add(pressed);
        return t;
    }

    protected static Button FlatButton(object content, string tip, double size, double radius) => new()
    {
        Width = size, Height = size, Margin = new Thickness(0, 0, 8, 0), ToolTip = tip, Cursor = Cursors.Hand,
        Focusable = false, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
        Content = content, Template = FlatTemplate(radius),
    };

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPOS
    {
        public IntPtr hwnd, hwndInsertAfter;
        public int x, y, cx, cy;
        public uint flags;
    }
}
