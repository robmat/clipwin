using System.Text.Json.Serialization;

namespace ClipWin.Models;

/// <summary>One entry in the clipboard history. Serialized to history.json.</summary>
public sealed class HistoryItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Plain text (CF_UNICODETEXT). Null for image-only / file-only items.</summary>
    public string? Text { get; set; }

    /// <summary>"HTML Format" clipboard payload (raw CF_HTML string), if present.</summary>
    public string? Html { get; set; }

    /// <summary>Rich Text Format payload, if present.</summary>
    public string? Rtf { get; set; }

    /// <summary>File name (not full path) of a PNG inside the images folder, if the item is an image.</summary>
    public string? ImageFile { get; set; }

    /// <summary>Full paths from CF_HDROP, if the item is a list of files.</summary>
    public List<string>? FilePaths { get; set; }

    /// <summary>Process name (without .exe) of the app that owned the clipboard when copied.</summary>
    public string? SourceApp { get; set; }

    public DateTime FirstCopiedAt { get; set; } = DateTime.Now;
    public DateTime LastCopiedAt { get; set; } = DateTime.Now;
    public int NumberOfCopies { get; set; } = 1;

    /// <summary>Pin shortcut letter (a..z, lowercase) or null when not pinned.</summary>
    public char? Pin { get; set; }

    /// <summary>Hash of the content used for de-duplication (see ClipboardContent.ComputeHash).</summary>
    public string ContentHash { get; set; } = "";

    [JsonIgnore] public bool IsPinned => Pin is not null;
    [JsonIgnore] public bool IsImage => ImageFile is not null;
    [JsonIgnore] public bool IsFiles => FilePaths is { Count: > 0 };

    /// <summary>Single-line title shown in the popup.</summary>
    [JsonIgnore]
    public string Title
    {
        get
        {
            if (!string.IsNullOrEmpty(Text))
            {
                var t = Text.Trim().Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
                return t.Length == 0 ? "(whitespace)" : t;
            }
            if (IsFiles) return string.Join(", ", FilePaths!.Select(Path.GetFileName));
            if (IsImage) return "(image)";
            return "(empty)";
        }
    }
}
