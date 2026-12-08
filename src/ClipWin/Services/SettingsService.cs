using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClipWin.Models;

namespace ClipWin.Services;

/// <summary>Loads and saves settings.json in the data directory (default %APPDATA%\ClipWin).</summary>
public sealed class SettingsService : ISettingsService
{
    private const string FileName = "settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        // Settings.LastPopupLeft/Top default to NaN, which plain JSON cannot represent.
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private readonly object _sync = new();

    public SettingsService(string? dataDirectory = null)
    {
        DataDirectory = dataDirectory
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClipWin");
        Directory.CreateDirectory(DataDirectory);
        Current = Load();
    }

    public string DataDirectory { get; }

    public string SettingsPath => Path.Combine(DataDirectory, FileName);

    public Settings Current { get; }

    /// <summary>Raised on the caller's thread after Save().</summary>
    public event EventHandler? Changed;

    public void Save()
    {
        lock (_sync)
        {
            var json = JsonSerializer.Serialize(Current, JsonOptions);
            AtomicFile.WriteAllText(SettingsPath, json);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private Settings Load()
    {
        var path = SettingsPath;
        if (!File.Exists(path)) return new Settings();

        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path, Encoding.UTF8), JsonOptions);
            if (settings is null) return new Settings();
            // Guard against "IgnoredApps": null in hand-edited files.
            settings.IgnoredApps ??= [];
            settings.IgnoredRegexes ??= [];
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            // Keep the unreadable file for inspection and start from defaults.
            try { File.Move(path, path + ".bak", overwrite: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return new Settings();
        }
    }
}

/// <summary>Writes a file atomically: temp file first, then move over the target.</summary>
internal static class AtomicFile
{
    public static void WriteAllText(string path, string content)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, path, overwrite: true);
    }
}
