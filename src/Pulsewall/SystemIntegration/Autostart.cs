using Microsoft.Win32;
using Pulsewall.Core;

namespace Pulsewall.SystemIntegration;

/// <summary>
/// "Start with Windows" via the per-user Run key (HKCU\...\Run). No admin rights,
/// easy to see and remove in Task Manager → Startup apps.
/// </summary>
public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "Pulsewall";

    // --background: starting with Windows shouldn't pop up the settings window.
    static string Command => $"\"{Environment.ProcessPath}\" --background";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string s && s.Length > 0;
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
            {
                key.SetValue(ValueName, Command);
                Log.Write($"Autostart on: {Command}");
            }
            else if (key.GetValue(ValueName) != null)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                Log.Write("Autostart off.");
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Autostart change failed: {ex.Message}");
        }
    }

    /// <summary>If the exe moved (e.g. a new build folder), point the Run entry at the current one.</summary>
    public static void RefreshPathIfEnabled()
    {
        if (!IsEnabled()) return;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key?.GetValue(ValueName) as string != Command) Set(true);
    }
}
