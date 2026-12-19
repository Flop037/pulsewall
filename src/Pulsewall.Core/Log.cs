namespace Pulsewall.Core;

/// <summary>Tiny local log in %LOCALAPPDATA%\Pulsewall\log.txt. Nothing leaves the PC.</summary>
public static class Log
{
    static readonly object Gate = new();
    public static string PathName { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulsewall", "log.txt");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                var fi = new FileInfo(PathName);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete(); // keep it small
                File.AppendAllText(PathName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
        }
        catch { /* logging must never crash the app */ }
    }
}
