using ClipWin.Models;
using ClipWin.Services;

namespace ClipWin.Tests;

public class SettingsServiceTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void MissingFile_UsesDefaults()
    {
        var service = new SettingsService(_dir.Path);

        Assert.Equal("Ctrl+Alt+V", service.Current.Hotkey);
        Assert.Equal(200, service.Current.HistorySize);
        Assert.False(File.Exists(service.SettingsPath));
    }

    [Fact]
    public void Save_ThenLoad_RoundTripsValues_IncludingEnumsAndNaN()
    {
        var service = new SettingsService(_dir.Path);
        service.Current.HistorySize = 50;
        service.Current.SearchMode = SearchMode.Regex;
        service.Current.PopupPosition = PopupPosition.Center;
        service.Current.SortBy = SortBy.NumberOfCopies;
        service.Current.IgnoredApps.Add("Notepad");
        service.Current.LastPopupLeft = 120.5;
        // LastPopupTop stays NaN (the default) and must survive the round trip.
        service.Save();

        var json = File.ReadAllText(service.SettingsPath);
        Assert.Contains("\"Regex\"", json);
        Assert.Contains("\"Center\"", json);

        var reloaded = new SettingsService(_dir.Path).Current;

        Assert.Equal(50, reloaded.HistorySize);
        Assert.Equal(SearchMode.Regex, reloaded.SearchMode);
        Assert.Equal(PopupPosition.Center, reloaded.PopupPosition);
        Assert.Equal(SortBy.NumberOfCopies, reloaded.SortBy);
        Assert.Contains("Notepad", reloaded.IgnoredApps);
        Assert.Equal(120.5, reloaded.LastPopupLeft);
        Assert.True(double.IsNaN(reloaded.LastPopupTop));
    }

    [Fact]
    public void Save_RaisesChanged()
    {
        var service = new SettingsService(_dir.Path);
        int raised = 0;
        service.Changed += (_, _) => raised++;

        service.Save();

        Assert.Equal(1, raised);
    }

    [Fact]
    public void Save_LeavesNoTempFileBehind()
    {
        var service = new SettingsService(_dir.Path);

        service.Save();

        Assert.True(File.Exists(service.SettingsPath));
        Assert.False(File.Exists(service.SettingsPath + ".tmp"));
    }

    [Fact]
    public void CorruptFile_IsRenamedToBak_AndDefaultsAreUsed()
    {
        var path = Path.Combine(_dir.Path, "settings.json");
        File.WriteAllText(path, "{ \"HistorySize\": [ broken");

        var service = new SettingsService(_dir.Path);

        Assert.Equal(200, service.Current.HistorySize);
        Assert.True(File.Exists(path + ".bak"));
        Assert.False(File.Exists(path));
    }
}
