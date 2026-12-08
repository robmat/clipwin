using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClipWin.Models;

namespace ClipWin.Services;

/// <summary>
/// In-memory clipboard history persisted to history.json with PNGs in images\.
/// Members are called on the UI thread; the debounced writer runs on a thread-pool thread and only touches
/// a serialized snapshot taken under lock.
/// </summary>
public sealed class HistoryStore : IHistoryStore
{
    private const string HistoryFileName = "history.json";
    private const int SaveDelayMs = 500;
    private const int RetryDelayMs = 5000;
    private const string ReservedPinLetters = "acnpvxz";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly ISettingsService _settings;
    private readonly string _historyPath;
    private readonly string _imagesDir;
    private readonly object _sync = new();      // guards _items, _view, _version
    private readonly object _fileLock = new();  // guards _writtenVersion and the history file
    private readonly System.Threading.Timer _saveTimer;

    // Most recent first. Insertion/dedup moves an item to index 0.
    private List<HistoryItem> _items;
    // Items ordered by Settings.SortBy; replaced (never mutated) on every change so callers can hold a snapshot.
    private IReadOnlyList<HistoryItem> _view = Array.Empty<HistoryItem>();
    private long _version;
    private long _writtenVersion;

    public HistoryStore(ISettingsService settings)
    {
        _settings = settings;
        _historyPath = Path.Combine(settings.DataDirectory, HistoryFileName);
        _imagesDir = Path.Combine(settings.DataDirectory, "images");
        Directory.CreateDirectory(_imagesDir);

        _items = Load(out bool loadedCleanly);
        if (loadedCleanly) DeleteOrphanImages();
        Rebuild();

        _saveTimer = new System.Threading.Timer(_ => Persist(synchronous: false), null,
            System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
    }

    public IReadOnlyList<HistoryItem> Items
    {
        get { lock (_sync) return _view; }
    }

    public event EventHandler? Changed;

    public HistoryItem Add(ClipboardContent content)
    {
        HistoryItem result;
        var hash = content.ComputeHash();
        var now = DateTime.Now;

        lock (_sync)
        {
            var existing = _items.FirstOrDefault(i => i.ContentHash == hash);
            if (existing is not null)
            {
                existing.LastCopiedAt = now;
                existing.NumberOfCopies++;
                existing.SourceApp = content.SourceApp ?? existing.SourceApp;
                existing.Html = content.Html ?? existing.Html;
                existing.Rtf = content.Rtf ?? existing.Rtf;
                MoveToTop(existing);
                result = existing;
            }
            else
            {
                result = new HistoryItem
                {
                    Text = content.Text,
                    Html = content.Html,
                    Rtf = content.Rtf,
                    FilePaths = content.FilePaths is { Count: > 0 } ? [.. content.FilePaths] : null,
                    SourceApp = content.SourceApp,
                    FirstCopiedAt = now,
                    LastCopiedAt = now,
                    NumberOfCopies = 1,
                    ContentHash = hash,
                };

                if (content.ImagePng is { Length: > 0 } png)
                {
                    var fileName = $"{Guid.NewGuid():N}.png";
                    Directory.CreateDirectory(_imagesDir);
                    File.WriteAllBytes(Path.Combine(_imagesDir, fileName), png);
                    result.ImageFile = fileName;
                }

                _items.Insert(0, result);
            }

            EnforceLimit(exclude: result);
            Rebuild();
            Touch();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return result;
    }

    public void Delete(HistoryItem item)
    {
        lock (_sync)
        {
            if (!_items.Remove(item)) return;
            DeleteImageFile(item);
            Rebuild();
            Touch();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool TogglePin(HistoryItem item)
    {
        lock (_sync)
        {
            if (item.Pin is not null)
            {
                item.Pin = null;
            }
            else
            {
                var letter = FindFreePinLetter();
                if (letter is null) return false;
                item.Pin = letter;
            }
            Rebuild();
            Touch();
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void ClearUnpinned()
    {
        lock (_sync)
        {
            foreach (var victim in _items.Where(i => !i.IsPinned).ToList())
            {
                _items.Remove(victim);
                DeleteImageFile(victim);
            }
            Rebuild();
            Touch();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearAll()
    {
        lock (_sync)
        {
            foreach (var item in _items) DeleteImageFile(item);
            _items.Clear();
            DeleteOrphanImages();
            Rebuild();
            Touch();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public string? GetImagePath(HistoryItem item)
    {
        if (string.IsNullOrEmpty(item.ImageFile)) return null;
        return Path.Combine(_imagesDir, Path.GetFileName(item.ImageFile));
    }

    public void Reapply()
    {
        lock (_sync)
        {
            EnforceLimit(exclude: null);
            Rebuild();
            Touch();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Flush()
    {
        _saveTimer.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        Persist(synchronous: true);
    }

    // ---- internals (call with _sync held unless noted) ----

    private void MoveToTop(HistoryItem item)
    {
        _items.Remove(item);
        _items.Insert(0, item);
    }

    /// <summary>Evicts the oldest unpinned items (and their PNGs) until HistorySize is respected.</summary>
    private void EnforceLimit(HistoryItem? exclude)
    {
        var limit = _settings.Current.HistorySize;
        if (limit <= 0) return;

        while (_items.Count > limit)
        {
            // The list is recency-ordered, so the oldest unpinned item is the last one.
            HistoryItem? victim = null;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var candidate = _items[i];
                if (candidate.IsPinned || candidate == exclude) continue;
                victim = candidate;
                break;
            }
            if (victim is null) break;

            _items.Remove(victim);
            DeleteImageFile(victim);
        }
    }

    private char? FindFreePinLetter()
    {
        for (char c = 'a'; c <= 'z'; c++)
        {
            if (ReservedPinLetters.Contains(c)) continue;
            if (!_items.Any(i => i.Pin == c)) return c;
        }
        return null;
    }

    private void Rebuild()
    {
        var sorted = _settings.Current.SortBy switch
        {
            SortBy.FirstCopiedAt => _items.OrderByDescending(i => i.FirstCopiedAt),
            SortBy.NumberOfCopies => _items.OrderByDescending(i => i.NumberOfCopies),
            _ => _items.OrderByDescending(i => i.LastCopiedAt),
        };
        _view = sorted.ToList();
    }

    private void Touch()
    {
        _version++;
        _saveTimer.Change(SaveDelayMs, System.Threading.Timeout.Infinite);
    }

    private void DeleteImageFile(HistoryItem item)
    {
        var path = GetImagePath(item);
        if (path is null) return;
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Removes PNGs in images\ that no item references. Only call when history was loaded cleanly.</summary>
    private void DeleteOrphanImages()
    {
        if (!Directory.Exists(_imagesDir)) return;

        var referenced = new HashSet<string>(
            _items.Where(i => i.ImageFile is not null).Select(i => Path.GetFileName(i.ImageFile!)),
            StringComparer.OrdinalIgnoreCase);

        foreach (var file in Directory.EnumerateFiles(_imagesDir))
        {
            if (referenced.Contains(Path.GetFileName(file))) continue;
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private List<HistoryItem> Load(out bool loadedCleanly)
    {
        loadedCleanly = true;
        if (!File.Exists(_historyPath)) return [];

        try
        {
            var list = JsonSerializer.Deserialize<List<HistoryItem>>(File.ReadAllText(_historyPath, Encoding.UTF8), JsonOptions);
            return list?.Where(i => i is not null).ToList() ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            loadedCleanly = false;
            try { File.Move(_historyPath, _historyPath + ".bak", overwrite: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return [];
        }
    }

    /// <summary>Writes the latest snapshot unless a newer one was already written.</summary>
    private void Persist(bool synchronous)
    {
        string json;
        long version;
        lock (_sync)
        {
            version = _version;
            json = JsonSerializer.Serialize(_items, JsonOptions);
        }

        lock (_fileLock)
        {
            if (version <= _writtenVersion) return;
            try
            {
                AtomicFile.WriteAllText(_historyPath, json);
                _writtenVersion = version;
            }
            catch (Exception) when (!synchronous)
            {
                // Background write failed: retry later. Flush() will surface errors synchronously.
                _saveTimer.Change(RetryDelayMs, System.Threading.Timeout.Infinite);
            }
        }
    }
}
