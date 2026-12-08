using System.Windows.Input;
using System.Windows.Interop;
using ClipWin.Native;

namespace ClipWin.Services;

/// <summary>
/// Registers one global hotkey via RegisterHotKey on a message-only window.
/// Must be created on the UI thread (WPF dispatcher).
/// </summary>
public sealed class HotkeyManager : IHotkeyManager
{
    private const int HotkeyId = 0x4357;
    private static readonly IntPtr HwndMessage = new(-3); // HWND_MESSAGE

    private readonly HwndSource _source;
    private (uint Modifiers, uint Vk)? _registered;
    private bool _disposed;

    public event EventHandler? Pressed;

    public HotkeyManager()
    {
        var parameters = new HwndSourceParameters("ClipWin.Hotkeys")
        {
            ParentWindow = HwndMessage,
            WindowStyle = 0,
            Width = 0,
            Height = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public bool Register(string hotkey)
    {
        if (_disposed) return false;
        if (!TryParse(hotkey, out var mods, out var key)) return false;

        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return false;

        var modifiers = ToNative(mods) | HotkeyNative.MOD_NOREPEAT;
        var previous = _registered;

        Unregister();
        if (TryRegisterNative(modifiers, vk)) return true;

        // Taken or invalid: restore the previous hotkey so the user keeps a working one.
        if (previous is { } prev) TryRegisterNative(prev.Modifiers, prev.Vk);
        return false;
    }

    /// <summary>Parses "Ctrl+Alt+V", "Win+Shift+C", "Ctrl+Shift+F12" (case-insensitive).</summary>
    public static bool TryParse(string text, out ModifierKeys mods, out Key key)
    {
        mods = ModifierKeys.None;
        key = Key.None;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;

        for (var i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    mods |= ModifierKeys.Control;
                    break;
                case "ALT":
                    mods |= ModifierKeys.Alt;
                    break;
                case "SHIFT":
                    mods |= ModifierKeys.Shift;
                    break;
                case "WIN":
                case "WINDOWS":
                    mods |= ModifierKeys.Windows;
                    break;
                default:
                    mods = ModifierKeys.None;
                    return false;
            }
        }

        var name = parts[^1];
        if (name.Length == 1 && char.IsDigit(name[0])) name = "D" + name; // "1" -> Key.D1

        if (!Enum.TryParse(name, true, out key) || !IsMainKey(key))
        {
            mods = ModifierKeys.None;
            key = Key.None;
            return false;
        }
        return true;
    }

    /// <summary>Formats as "Ctrl+Alt+Shift+Win+Key"; D1 becomes "1".</summary>
    public static string Format(ModifierKeys mods, Key key)
    {
        var parts = new List<string>(5);
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        parts.Add(key is >= Key.D0 and <= Key.D9
            ? ((int)key - (int)Key.D0).ToString()
            : key.ToString());
        return string.Join('+', parts);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Unregister();
        _disposed = true;
        _source.Dispose();
    }

    private bool TryRegisterNative(uint modifiers, uint vk)
    {
        if (!HotkeyNative.RegisterHotKey(_source.Handle, HotkeyId, modifiers, vk)) return false;
        _registered = (modifiers, vk);
        return true;
    }

    private void Unregister()
    {
        if (_registered is null) return;
        HotkeyNative.UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = null;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == HotkeyNative.WM_HOTKEY && wParam.ToInt64() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke(this, EventArgs.Empty);
        }
        return IntPtr.Zero;
    }

    private static uint ToNative(ModifierKeys mods)
    {
        uint result = 0;
        if (mods.HasFlag(ModifierKeys.Alt)) result |= HotkeyNative.MOD_ALT;
        if (mods.HasFlag(ModifierKeys.Control)) result |= HotkeyNative.MOD_CONTROL;
        if (mods.HasFlag(ModifierKeys.Shift)) result |= HotkeyNative.MOD_SHIFT;
        if (mods.HasFlag(ModifierKeys.Windows)) result |= HotkeyNative.MOD_WIN;
        return result;
    }

    private static bool IsMainKey(Key key) => Enum.IsDefined(key) && key switch
    {
        Key.None => false,
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt => false,
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin => false,
        _ => true,
    };
}
