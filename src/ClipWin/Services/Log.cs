using System.Diagnostics;

namespace ClipWin.Services;

/// <summary>Minimal append-only log at %APPDATA%\ClipWin\clipwin.log (trimmed when it grows past 1 MB).</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClipWin", "clipwin.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string source, Exception? ex) => Write("ERROR", $"[{source}] {ex}");

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}";
        Debug.Write(line);
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 1_000_000) File.Delete(FilePath);
                File.AppendAllText(FilePath, line);
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
