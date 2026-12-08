using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using ClipWin.Models;
using ClipWin.Native;

namespace ClipWin.Services;

/// <summary>Puts history items back on the clipboard and simulates Ctrl+V in the previously active window.</summary>
public sealed class PasteService : IPasteService
{
    private const ushort UnassignedVk = 0xE8;

    private readonly Func<HistoryItem, string?> _imagePathResolver;

    public PasteService(Func<HistoryItem, string?> imagePathResolver)
    {
        _imagePathResolver = imagePathResolver;
    }

    // ------------------------------------------------------------------ clipboard

    public void CopyToClipboard(HistoryItem item, bool plainTextOnly)
    {
        var data = new DataObject();
        bool any = false;

        if (plainTextOnly)
        {
            // Fall back to file names for file items so "plain" paste still produces something.
            var plain = item.Text ?? (item.IsFiles ? string.Join(Environment.NewLine, item.FilePaths!) : null);
            if (!string.IsNullOrEmpty(plain))
            {
                data.SetText(plain, TextDataFormat.UnicodeText);
                any = true;
            }
        }

        if (!any)
        {
            if (!string.IsNullOrEmpty(item.Text))
            {
                data.SetText(item.Text, TextDataFormat.UnicodeText);
                any = true;
            }
            // Raw CF_HTML payload (with its header) so it round-trips unchanged.
            if (!string.IsNullOrEmpty(item.Html)) { data.SetData(DataFormats.Html, item.Html); any = true; }
            if (!string.IsNullOrEmpty(item.Rtf)) { data.SetData(DataFormats.Rtf, item.Rtf); any = true; }

            if (item.IsImage && TryLoadImage(item, out var bitmap, out var pngBytes))
            {
                data.SetImage(bitmap);
                data.SetData("PNG", new MemoryStream(pngBytes));
                any = true;
            }

            if (item.IsFiles)
            {
                var sc = new StringCollection();
                sc.AddRange(item.FilePaths!.ToArray());
                data.SetFileDropList(sc);
                any = true;
            }
        }

        if (!any) return; // nothing restorable

        // Marker so ClipboardMonitor ignores our own write (empty payload is enough; a stream is stored raw).
        data.SetData(ClipboardMonitor.SelfFormatName, new MemoryStream([1]));

        SetClipboardWithRetry(data);
    }

    private bool TryLoadImage(HistoryItem item, out BitmapSource bitmap, out byte[] pngBytes)
    {
        bitmap = null!;
        pngBytes = [];
        try
        {
            var path = _imagePathResolver(item);
            if (path is null || !File.Exists(path)) return false;
            pngBytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(pngBytes);
            var frame = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            frame.Freeze();
            bitmap = frame;
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PasteService] image load failed: {ex.Message}");
            return false;
        }
    }

    private static void SetClipboardWithRetry(DataObject data)
    {
        const int attempts = 10;
        for (int i = 0; ; i++)
        {
            try
            {
                Clipboard.SetDataObject(data, true);
                return;
            }
            catch (COMException) when (i < attempts - 1)
            {
                // CLIPBRD_E_CANT_OPEN: another process holds the clipboard right now.
                Thread.Sleep(20);
            }
        }
    }

    // ------------------------------------------------------------------ paste

    public async Task PasteIntoAsync(IntPtr targetWindow)
    {
        try
        {
            if (targetWindow != IntPtr.Zero && ClipboardNative.IsWindow(targetWindow))
            {
                ReleaseModifiers();
                ForceForeground(targetWindow);

                // Give the target time to process activation and focus restore; poll briefly.
                await Task.Delay(60);
                for (int i = 0; i < 5 && ClipboardNative.GetForegroundWindow() != targetWindow; i++)
                    await Task.Delay(30);
            }
            else
            {
                // No known target: never fire Ctrl+V into whatever happens to be focused.
                Log.Info("Paste skipped: no target window (item was only copied).");
                return;
            }

            if (ClipboardNative.GetForegroundWindow() != targetWindow)
                Log.Info($"Paste: target 0x{targetWindow:X} did not become foreground; sending Ctrl+V anyway.");
            SendCtrlV();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PasteService] paste failed: {ex}");
        }
    }

    /// <summary>Brings a window to the foreground even when Windows' focus-stealing rules would refuse it.</summary>
    internal static void ForceForeground(IntPtr hwnd)
    {
        if (ClipboardNative.IsIconic(hwnd)) ClipboardNative.ShowWindow(hwnd, ClipboardNative.SW_RESTORE);
        if (ClipboardNative.GetForegroundWindow() == hwnd) return;

        // Attach to the foreground thread's input queue so SetForegroundWindow is permitted.
        var fg = ClipboardNative.GetForegroundWindow();
        uint fgThread = fg != IntPtr.Zero ? ClipboardNative.GetWindowThreadProcessId(fg, out _) : 0;
        uint cur = ClipboardNative.GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != cur && ClipboardNative.AttachThreadInput(cur, fgThread, true);
        try
        {
            ClipboardNative.AllowSetForegroundWindow(unchecked((uint)-1)); // ASFW_ANY
            ClipboardNative.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) ClipboardNative.AttachThreadInput(cur, fgThread, false);
        }

        if (ClipboardNative.GetForegroundWindow() != hwnd)
        {
            // Fallback: any synthetic key counts as user input and lifts the foreground lock.
            // Use an unassigned virtual key: an Alt tap would open the menu bar in apps like Notepad
            // and swallow the following Ctrl+V.
            SendKeys([Key(UnassignedVk, false), Key(UnassignedVk, true)]);
            ClipboardNative.SetForegroundWindow(hwnd);
        }
    }

    /// <summary>Releases Alt/Shift/Win that the user may still be holding (e.g. from Alt+Enter).</summary>
    private static void ReleaseModifiers()
    {
        ushort[] mods =
        [
            ClipboardNative.VK_LMENU, ClipboardNative.VK_RMENU,
            ClipboardNative.VK_LSHIFT, ClipboardNative.VK_RSHIFT,
            ClipboardNative.VK_LWIN, ClipboardNative.VK_RWIN,
        ];
        var ups = mods
            .Where(vk => (ClipboardNative.GetAsyncKeyState(vk) & 0x8000) != 0)
            .Select(vk => Key(vk, true))
            .ToArray();
        if (ups.Length > 0) SendKeys(ups);
    }

    private static void SendCtrlV()
    {
        SendKeys(
        [
            Key(ClipboardNative.VK_CONTROL, false),
            Key(ClipboardNative.VK_V, false),
            Key(ClipboardNative.VK_V, true),
            Key(ClipboardNative.VK_CONTROL, true),
        ]);
    }

    private static ClipboardNative.INPUT Key(ushort vk, bool up) => new()
    {
        type = ClipboardNative.INPUT_KEYBOARD,
        u = new ClipboardNative.INPUTUNION
        {
            ki = new ClipboardNative.KEYBDINPUT
            {
                wVk = vk,
                wScan = (ushort)ClipboardNative.MapVirtualKeyW(vk, 0),
                dwFlags = up ? ClipboardNative.KEYEVENTF_KEYUP : 0,
            },
        },
    };

    private static void SendKeys(ClipboardNative.INPUT[] inputs)
    {
        uint sent = ClipboardNative.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<ClipboardNative.INPUT>());
        if (sent != inputs.Length)
            Debug.WriteLine($"[PasteService] SendInput sent {sent}/{inputs.Length}, error {Marshal.GetLastWin32Error()}");
    }
}
