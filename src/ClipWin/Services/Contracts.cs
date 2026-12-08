using ClipWin.Models;

namespace ClipWin.Services;

// Public contracts between components. Implementations live in separate files.
// Keep these stable: several components are written in parallel against them.

/// <summary>Loads/saves settings.json. Implementation: SettingsService.</summary>
public interface ISettingsService
{
    Settings Current { get; }
    /// <summary>Raised (on the caller's thread) after Save().</summary>
    event EventHandler? Changed;
    void Save();
    string DataDirectory { get; }
}

/// <summary>Holds the history in memory and persists it. Implementation: HistoryStore. All members must be called on the UI thread.</summary>
public interface IHistoryStore
{
    /// <summary>Items ordered according to Settings.SortBy (pins NOT separated; the popup does that).</summary>
    IReadOnlyList<HistoryItem> Items { get; }
    event EventHandler? Changed;

    /// <summary>Adds or dedups content; saves the image PNG to disk if present. Returns the resulting item.</summary>
    HistoryItem Add(ClipboardContent content);
    void Delete(HistoryItem item);
    /// <summary>Toggles pin; assigns a free letter (a..z excluding a,c,n,p,v,x,z). Returns false if no letter free.</summary>
    bool TogglePin(HistoryItem item);
    void ClearUnpinned();
    void ClearAll();
    /// <summary>Full path of an image item's PNG, or null.</summary>
    string? GetImagePath(HistoryItem item);
    /// <summary>Re-applies HistorySize limit and sort order (call after settings change).</summary>
    void Reapply();
    /// <summary>Flushes pending debounced writes synchronously.</summary>
    void Flush();
}

/// <summary>Watches the clipboard. Implementation: ClipboardMonitor (uses a hidden HwndSource message window).</summary>
public interface IClipboardMonitor : IDisposable
{
    /// <summary>Raised on the UI thread with captured content that passed all ignore filters.</summary>
    event EventHandler<ClipboardContent>? Captured;
    void Start();
    /// <summary>Ignore the next clipboard change only.</summary>
    void IgnoreNextCopy();
}

/// <summary>Writes items back to the clipboard and simulates paste. Implementation: PasteService.</summary>
public interface IPasteService
{
    /// <summary>Puts the item on the clipboard (all formats, or plain text only) plus the ClipWin.Self marker.</summary>
    void CopyToClipboard(HistoryItem item, bool plainTextOnly);
    /// <summary>Activates target window and sends Ctrl+V. Call after the popup is hidden.</summary>
    Task PasteIntoAsync(IntPtr targetWindow);
}

/// <summary>Registers one global hotkey. Implementation: HotkeyManager (RegisterHotKey on a message-only HwndSource).</summary>
public interface IHotkeyManager : IDisposable
{
    event EventHandler? Pressed;
    /// <summary>Parses "Ctrl+Alt+V" etc. and (re)registers. Returns false if parse failed or the hotkey is taken.</summary>
    bool Register(string hotkey);
}

/// <summary>Filters and ranks history items. Implementation: SearchService (pure, no WPF dependencies).</summary>
public interface ISearchService
{
    IReadOnlyList<SearchResult> Search(IEnumerable<HistoryItem> items, string query, SearchMode mode);
}

/// <summary>A search hit. Ranges index into item.Title (for highlighting); empty when query is empty.</summary>
public sealed record SearchResult(HistoryItem Item, IReadOnlyList<(int Start, int Length)> Ranges, double Score);
