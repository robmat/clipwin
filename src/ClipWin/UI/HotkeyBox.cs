using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClipWin.Services;

namespace ClipWin.UI;

/// <summary>
/// Read-only TextBox that records a key combination into <see cref="Hotkey"/> (e.g. "Ctrl+Alt+V").
/// At least one modifier is required; Backspace/Delete clears.
/// </summary>
public sealed class HotkeyBox : TextBox
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(
        nameof(Hotkey),
        typeof(string),
        typeof(HotkeyBox),
        new FrameworkPropertyMetadata(
            string.Empty,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnHotkeyChanged));

    public string Hotkey
    {
        get => (string)GetValue(HotkeyProperty);
        set => SetValue(HotkeyProperty, value);
    }

    public HotkeyBox()
    {
        IsReadOnly = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Tab)
        {
            base.OnPreviewKeyDown(e); // keep keyboard navigation working
            return;
        }

        e.Handled = true;

        if (key is Key.Back or Key.Delete)
        {
            Hotkey = string.Empty;
            return;
        }

        if (key == Key.None || IsModifierKey(key)) return;

        var mods = Keyboard.Modifiers &
                   (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows);
        if (mods == ModifierKeys.None) return; // require at least one modifier

        Hotkey = HotkeyManager.Format(mods, key);
    }

    private static void OnHotkeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((HotkeyBox)d).Text = e.NewValue as string ?? string.Empty;
    }

    private static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
}
