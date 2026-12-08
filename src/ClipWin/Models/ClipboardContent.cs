using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace ClipWin.Models;

/// <summary>Snapshot of what was read from the system clipboard by ClipboardMonitor.</summary>
public sealed class ClipboardContent
{
    public string? Text { get; init; }
    public string? Html { get; init; }
    public string? Rtf { get; init; }
    /// <summary>Frozen bitmap (call Freeze before handing over threads).</summary>
    public BitmapSource? Image { get; init; }
    /// <summary>Raw PNG bytes of Image, filled by the monitor (used for hashing and saving).</summary>
    public byte[]? ImagePng { get; init; }
    public List<string>? FilePaths { get; init; }
    public string? SourceApp { get; init; }

    public bool IsEmpty =>
        string.IsNullOrEmpty(Text) && ImagePng is null && (FilePaths is null || FilePaths.Count == 0);

    /// <summary>Stable hash: text if present, otherwise files, otherwise image bytes.</summary>
    public string ComputeHash()
    {
        byte[] data;
        if (!string.IsNullOrEmpty(Text)) data = Encoding.UTF8.GetBytes("T:" + Text);
        else if (FilePaths is { Count: > 0 }) data = Encoding.UTF8.GetBytes("F:" + string.Join("|", FilePaths));
        else if (ImagePng is not null) data = ImagePng;
        else data = [];
        return Convert.ToHexString(SHA256.HashData(data));
    }
}
