using Microsoft.Win32;

namespace ClipWin.Services;

/// <summary>"Start with Windows" via HKCU\...\Run.</summary>
public static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ClipWin";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) is string;
    }

    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key is null)
        {
            if (!enabled) return;
            using var created = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            created.SetValue(ValueName, Quoted(), RegistryValueKind.String);
            return;
        }

        if (enabled)
            key.SetValue(ValueName, Quoted(), RegistryValueKind.String);
        else if (key.GetValue(ValueName) is not null)
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    private static string Quoted() =>
        "\"" + (Environment.ProcessPath ?? throw new InvalidOperationException("Process path unavailable.")) + "\"";
}
