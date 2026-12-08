namespace ClipWin.Models;

public enum SearchMode { Exact, Fuzzy, Regex, Mixed }
public enum PopupPosition { Cursor, Center, LastPosition }
public enum PinPosition { Top, Bottom }
public enum SortBy { LastCopiedAt, FirstCopiedAt, NumberOfCopies }

/// <summary>User settings, serialized to settings.json. All properties must have sensible defaults.</summary>
public sealed class Settings
{
    // General
    /// <summary>Hotkey in the form "Ctrl+Alt+V" (modifiers: Ctrl, Alt, Shift, Win; key: System.Windows.Input.Key name).</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+V";
    public bool StartWithWindows { get; set; } = false;
    /// <summary>When true, Enter copies AND pastes into the previously focused app; Alt+Enter does the opposite.</summary>
    public bool PasteAutomatically { get; set; } = true;
    /// <summary>When true, Enter pastes plain text only; Shift+Enter always pastes plain text.</summary>
    public bool PasteWithoutFormatting { get; set; } = false;
    public SearchMode SearchMode { get; set; } = SearchMode.Fuzzy;

    // Storage
    public int HistorySize { get; set; } = 200;
    public bool SaveText { get; set; } = true;
    public bool SaveImages { get; set; } = true;
    public bool SaveFiles { get; set; } = true;
    public SortBy SortBy { get; set; } = SortBy.LastCopiedAt;
    public bool ClearOnExit { get; set; } = false;

    // Appearance
    public PopupPosition PopupPosition { get; set; } = PopupPosition.Cursor;
    public PinPosition PinPosition { get; set; } = PinPosition.Top;
    public int ItemsVisible { get; set; } = 15;
    public int TitleMaxLength { get; set; } = 80;
    public bool ShowSearchBox { get; set; } = true;
    public bool ShowSourceAppIcon { get; set; } = true;
    public int PreviewDelayMs { get; set; } = 1500;
    public double LastPopupLeft { get; set; } = double.NaN;
    public double LastPopupTop { get; set; } = double.NaN;

    // Ignore
    /// <summary>Process names (without .exe, case-insensitive) whose copies are ignored, e.g. "KeePassXC".</summary>
    public List<string> IgnoredApps { get; set; } = ["KeePass", "KeePassXC", "1Password", "Bitwarden"];
    /// <summary>Regexes; text items matching any of them are ignored.</summary>
    public List<string> IgnoredRegexes { get; set; } = [];
    /// <summary>Respect password-manager clipboard hints (ExcludeClipboardContentFromMonitorProcessing etc.).</summary>
    public bool RespectConcealedFormats { get; set; } = true;

    // Runtime state
    public bool Paused { get; set; } = false;
}
