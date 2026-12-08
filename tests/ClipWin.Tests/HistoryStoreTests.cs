using ClipWin.Models;
using ClipWin.Services;

namespace ClipWin.Tests;

public class HistoryStoreTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    private static ClipboardContent Text(string text) => new() { Text = text, SourceApp = "tests" };

    private (SettingsService settings, HistoryStore store) Open()
    {
        var settings = new SettingsService(_dir.Path);
        return (settings, new HistoryStore(settings));
    }

    private static string[] Texts(IHistoryStore store) => store.Items.Select(i => i.Text!).ToArray();

    [Fact]
    public void Add_DuplicateContent_MovesItemToTop_IncrementsCopies_KeepsFirstCopiedAt()
    {
        var (_, store) = Open();
        var a = store.Add(Text("a"));
        store.Add(Text("b"));
        var firstCopiedA = a.FirstCopiedAt;

        var again = store.Add(Text("a"));

        Assert.Same(a, again);
        Assert.Equal(["a", "b"], Texts(store));
        Assert.Equal(2, a.NumberOfCopies);
        Assert.Equal(firstCopiedA, a.FirstCopiedAt);
        Assert.True(a.LastCopiedAt >= firstCopiedA);
    }

    [Fact]
    public void Add_NewContent_IsPlacedFirst()
    {
        var (_, store) = Open();

        store.Add(Text("one"));
        store.Add(Text("two"));

        Assert.Equal(["two", "one"], Texts(store));
    }

    [Fact]
    public void HistorySize_EvictsOldestUnpinnedItems()
    {
        var (settings, store) = Open();
        settings.Current.HistorySize = 3;

        for (int i = 1; i <= 5; i++) store.Add(Text($"item{i}"));

        Assert.Equal(["item5", "item4", "item3"], Texts(store));
    }

    [Fact]
    public void HistorySize_NeverEvictsPinnedItems()
    {
        var (settings, store) = Open();
        settings.Current.HistorySize = 2;

        var pinned = store.Add(Text("keep"));
        Assert.True(store.TogglePin(pinned));
        store.Add(Text("x1"));
        store.Add(Text("x2"));
        store.Add(Text("x3"));

        Assert.Equal(2, store.Items.Count);
        Assert.Contains(pinned, store.Items);
        Assert.Contains(store.Items, i => i.Text == "x3");
        Assert.DoesNotContain(store.Items, i => i.Text == "x1");
    }

    [Fact]
    public void TogglePin_AssignsLetters_SkippingReservedOnes()
    {
        var (_, store) = Open();
        var first = store.Add(Text("first"));
        var second = store.Add(Text("second"));

        Assert.True(store.TogglePin(first));
        Assert.Equal('b', first.Pin); // 'a' is reserved

        Assert.True(store.TogglePin(second));
        Assert.Equal('d', second.Pin); // 'c' is reserved
    }

    [Fact]
    public void TogglePin_Twice_Unpins_AndFreesTheLetter()
    {
        var (_, store) = Open();
        var first = store.Add(Text("first"));
        var second = store.Add(Text("second"));
        store.TogglePin(first);

        store.TogglePin(first);
        Assert.Null(first.Pin);

        store.TogglePin(second);
        Assert.Equal('b', second.Pin);
    }

    [Fact]
    public void ClearUnpinned_KeepsPinnedItems()
    {
        var (_, store) = Open();
        var keep = store.Add(Text("keep"));
        store.Add(Text("drop"));
        store.TogglePin(keep);

        store.ClearUnpinned();

        Assert.Equal(["keep"], Texts(store));
    }

    [Fact]
    public void ClearAll_RemovesEverything()
    {
        var (_, store) = Open();
        store.Add(Text("a"));
        store.TogglePin(store.Add(Text("b")));

        store.ClearAll();

        Assert.Empty(store.Items);
    }

    [Fact]
    public void Delete_RemovesOnlyThatItem()
    {
        var (_, store) = Open();
        var a = store.Add(Text("a"));
        store.Add(Text("b"));

        store.Delete(a);

        Assert.Equal(["b"], Texts(store));
    }

    [Fact]
    public void Changed_IsRaisedAfterMutations()
    {
        var (_, store) = Open();
        int raised = 0;
        store.Changed += (_, _) => raised++;

        store.Add(Text("a"));
        store.TogglePin(store.Items[0]);
        store.Delete(store.Items[0]);

        Assert.Equal(3, raised);
    }

    [Fact]
    public void Persistence_RoundTrips_AfterFlush()
    {
        var (_, store) = Open();
        store.Add(Text("one"));
        var two = store.Add(Text("two"));
        store.Add(Text("one")); // dedup: one has NumberOfCopies = 2
        store.TogglePin(two);
        var before = store.Items.ToList();
        store.Flush();

        var (_, reloaded) = Open();

        Assert.Equal(before.Count, reloaded.Items.Count);
        for (int i = 0; i < before.Count; i++)
        {
            Assert.Equal(before[i].Id, reloaded.Items[i].Id);
            Assert.Equal(before[i].Text, reloaded.Items[i].Text);
            Assert.Equal(before[i].Pin, reloaded.Items[i].Pin);
            Assert.Equal(before[i].NumberOfCopies, reloaded.Items[i].NumberOfCopies);
            Assert.Equal(before[i].FirstCopiedAt, reloaded.Items[i].FirstCopiedAt);
            Assert.Equal(before[i].ContentHash, reloaded.Items[i].ContentHash);
        }
        Assert.Equal('b', reloaded.Items.Single(i => i.Text == "two").Pin);
    }

    [Fact]
    public void Persistence_WritesHistoryJsonFile()
    {
        var (_, store) = Open();
        store.Add(Text("hello"));

        store.Flush();

        Assert.True(File.Exists(Path.Combine(_dir.Path, "history.json")));
    }

    [Fact]
    public void CorruptHistoryFile_IsBackedUp_AndStoreStartsEmpty()
    {
        var historyPath = Path.Combine(_dir.Path, "history.json");
        File.WriteAllText(historyPath, "{ not valid json");

        var (_, store) = Open();

        Assert.Empty(store.Items);
        Assert.True(File.Exists(historyPath + ".bak"));
    }
}
