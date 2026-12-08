using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipWin.Models;
using ClipWin.Services;

namespace ClipWin.UI;

/// <summary>One visible row of the popup list.</summary>
public sealed class HistoryRowViewModel
{
    private readonly Func<HistoryItem, string?> _imagePath;
    private ImageSource? _thumb;
    private bool _thumbLoaded;
    private ImageSource? _icon;
    private bool _iconLoaded;
    private readonly bool _showIcon;

    public HistoryRowViewModel(SearchResult result, Settings settings, Func<HistoryItem, string?> imagePath)
    {
        Item = result.Item;
        _imagePath = imagePath;
        _showIcon = settings.ShowSourceAppIcon;
        Runs = BuildRuns(result, Math.Max(5, settings.TitleMaxLength));
    }

    public HistoryItem Item { get; }
    public IReadOnlyList<(string Text, bool Bold)> Runs { get; }

    /// <summary>"Ctrl+1" or "Ctrl+B"; set by the popup after layout of the list.</summary>
    public string Shortcut { get; set; } = "";
    /// <summary>1..9 for the first nine unpinned rows, else 0.</summary>
    public int Number { get; set; }
    public bool StartsSecondGroup { get; set; }

    public Thickness SeparatorThickness => StartsSecondGroup ? new Thickness(0, 1, 0, 0) : new Thickness(0);
    public Visibility PinVisibility => Item.IsPinned ? Visibility.Visible : Visibility.Collapsed;
    public bool ShowImage => Item.IsImage && Thumbnail is not null;
    public Visibility TitleVisibility => ShowImage ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ImageVisibility => ShowImage ? Visibility.Visible : Visibility.Collapsed;
    public Visibility IconVisibility => Icon is not null ? Visibility.Visible : Visibility.Hidden;

    public ImageSource? Icon
    {
        get
        {
            if (!_iconLoaded)
            {
                _iconLoaded = true;
                _icon = _showIcon ? AppIconCache.Get(Item.SourceApp) : null;
            }
            return _icon;
        }
    }

    public ImageSource? Thumbnail
    {
        get
        {
            if (!_thumbLoaded)
            {
                _thumbLoaded = true;
                _thumb = LoadImage(80);
            }
            return _thumb;
        }
    }

    public ImageSource? LoadImage(int decodeHeight)
    {
        try
        {
            var path = _imagePath(Item);
            if (path is null || !File.Exists(path)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelHeight = decodeHeight;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static string Visible(char c) => c switch
    {
        ' ' => "·",
        '\n' => "⏎",
        '\r' => "",
        '\t' => "⇥",
        _ => c.ToString(),
    };

    private static IReadOnlyList<(string, bool)> BuildRuns(SearchResult r, int max)
    {
        var item = r.Item;
        var title = item.Title;
        string[] pieces;
        var bold = new bool[title.Length];
        var text = item.Text;
        if (!string.IsNullOrEmpty(text) && string.IsNullOrWhiteSpace(text))
        {
            pieces = text.Select(Visible).ToArray();
            bold = new bool[pieces.Length];
        }
        else
        {
            var src = !string.IsNullOrEmpty(text) ? text.Trim() : title;
            if (src.Length != title.Length) src = title;
            // Inner spaces stay plain; only newlines/tabs get visible glyphs.
            pieces = src.Select(c => c == ' ' ? " " : Visible(c)).ToArray();
            foreach (var (s, l) in r.Ranges)
                for (var i = Math.Max(0, s); i < Math.Min(title.Length, s + l); i++) bold[i] = true;
        }

        var runs = new List<(string, bool)>();
        var sb = new System.Text.StringBuilder();
        var cur = false;
        var count = 0;
        for (var i = 0; i < pieces.Length; i++)
        {
            if (count >= max)
            {
                if (sb.Length > 0) runs.Add((sb.ToString(), cur));
                sb.Clear();
                runs.Add(("…", false));
                return runs;
            }
            var b = i < bold.Length && bold[i];
            if (b != cur && sb.Length > 0) { runs.Add((sb.ToString(), cur)); sb.Clear(); }
            cur = b;
            sb.Append(pieces[i]);
            if (pieces[i].Length > 0) count++;
        }
        if (sb.Length > 0) runs.Add((sb.ToString(), cur));
        return runs;
    }
}

/// <summary>Attached property that fills a TextBlock with bold/normal runs from a row view-model.</summary>
public static class RowText
{
    public static readonly DependencyProperty RowProperty = DependencyProperty.RegisterAttached(
        "Row", typeof(HistoryRowViewModel), typeof(RowText), new PropertyMetadata(null, OnRowChanged));

    public static HistoryRowViewModel? GetRow(DependencyObject o) => (HistoryRowViewModel?)o.GetValue(RowProperty);
    public static void SetRow(DependencyObject o, HistoryRowViewModel? v) => o.SetValue(RowProperty, v);

    private static void OnRowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.Inlines.Clear();
        if (e.NewValue is not HistoryRowViewModel vm) return;
        foreach (var (text, bold) in vm.Runs)
        {
            var run = new Run(text);
            if (bold) run.FontWeight = FontWeights.Bold;
            tb.Inlines.Add(run);
        }
    }
}

/// <summary>Resolves a process name to its icon; caches successes and failures.</summary>
public static class AppIconCache
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Get(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        if (Cache.TryGetValue(processName, out var cached)) return cached;
        ImageSource? result = null;
        try
        {
            string? path = null;
            var procs = Process.GetProcessesByName(processName);
            foreach (var p in procs)
            {
                if (path is null)
                {
                    try { path = p.MainModule?.FileName; } catch { }
                }
                p.Dispose();
            }
            if (path is not null)
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                {
                    var src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    result = src;
                }
            }
        }
        catch { result = null; }
        Cache[processName] = result;
        return result;
    }
}
