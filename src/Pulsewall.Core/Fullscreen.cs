namespace Pulsewall.Core;

public readonly record struct Box(int Left, int Top, int Right, int Bottom);

/// <summary>Decides whether the foreground window is a full-screen app (game, video, slides).</summary>
public static class Fullscreen
{
    // Shell classes that may cover the screen but are the desktop itself.
    static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
    };

    /// <summary>
    /// Full screen on a monitor we draw on? A game on the other screen shouldn't stop our visualizer.
    /// </summary>
    public static bool ShouldPause(int notificationState, string? foregroundClass, Box window, Box monitor, IEnumerable<Box> covered) =>
        covered.Contains(monitor) && IsFullscreen(notificationState, foregroundClass, window, monitor);

    /// <summary>
    /// True when no covered monitor shows its wallpaper, so audio capture can stop too.
    /// With two monitors and a game on one, the other keeps its visualizer.
    /// </summary>
    public static bool AllCoveredHidden(Box? fullscreenMonitor, IReadOnlyCollection<Box> covered) =>
        fullscreenMonitor is { } fs && covered.Count > 0 && covered.All(b => b == fs);

    /// <param name="notificationState">Result of SHQueryUserNotificationState.</param>
    public static bool IsFullscreen(int notificationState, string? foregroundClass, Box window, Box monitor)
    {
        // 3 = D3D full screen, 4 = presentation mode. (2 = "busy" also fires for ordinary maximised apps.)
        if (notificationState is 3 or 4) return true;
        if (foregroundClass is null || ShellClasses.Contains(foregroundClass)) return false;
        // Borderless full-screen games: the window covers the whole monitor, taskbar included.
        return window.Left <= monitor.Left && window.Top <= monitor.Top &&
               window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;
    }
}
