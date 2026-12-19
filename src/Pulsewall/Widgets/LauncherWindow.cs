using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulsewall.Core;

namespace Pulsewall.Widgets;

/// <summary>The app launcher widget: a dock of app icons; click one to open the app.</summary>
public sealed class LauncherWindow : PinnedWindow
{
    readonly WrapPanel _row = new() { MaxWidth = 8 * 64 };
    List<LaunchApp> _apps = [];
    bool _dark = true;

    public LauncherWindow()
    {
        Title = "Pulsewall launcher";
        Card.Padding = new Thickness(12, 12, 4, 12);
        Card.Child = _row;
    }

    public void Apply(IReadOnlyList<LaunchApp> apps, AppTheme theme, bool card)
    {
        _dark = theme == AppTheme.Dark;
        Card.Background = card ? Brush(CardColor(_dark)) : Brushes.Transparent;
        if (apps.SequenceEqual(_apps) && _row.Children.Count > 0) return;
        _apps = [.. apps];
        _row.Children.Clear();
        if (_apps.Count == 0)
        {
            _row.Children.Add(new TextBlock
            {
                Text = "Pick apps in Settings → Widgets", Margin = new Thickness(4, 6, 12, 6), FontSize = 14,
                Foreground = Brush(_dark ? Color.FromArgb(0xCC, 255, 255, 255) : Color.FromArgb(0xCC, 0x1C, 0x1B, 0x22)),
            });
            return;
        }
        foreach (var app in _apps)
        {
            var icon = AppCatalog.Icon(app.Target, 96);
            object content = icon != null
                ? new Image { Source = icon, Width = 44, Height = 44 }
                : new TextBlock { Text = app.Name[..1].ToUpperInvariant(), FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            var b = FlatButton(content, app.Name, 56, radius: 14);
            if (icon == null) b.Background = Brush(Color.FromArgb(0x55, 0x80, 0x80, 0x90));
            b.Click += (_, _) => AppCatalog.Launch(app);
            _row.Children.Add(b);
        }
    }
}
