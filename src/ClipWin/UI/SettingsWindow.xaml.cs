using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClipWin.Models;
using ClipWin.Services;

namespace ClipWin.UI;

/// <summary>
/// Settings dialog. Controls are loaded from settings.Current into a separate working state;
/// nothing touches settings.Current until Save succeeds validation.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly ISettingsService _settings;
    private readonly IHotkeyManager _hotkeys;
    private readonly IHistoryStore _store;
    private readonly ObservableCollection<string> _ignoredApps;
    private readonly ObservableCollection<string> _ignoredRegexes;

    public SettingsWindow(ISettingsService settings, IHotkeyManager hotkeys, IHistoryStore store)
    {
        InitializeComponent();
        _settings = settings;
        _hotkeys = hotkeys;
        _store = store;

        SearchModeBox.ItemsSource = Enum.GetValues<SearchMode>();
        SortByBox.ItemsSource = Enum.GetValues<SortBy>();
        PopupPositionBox.ItemsSource = Enum.GetValues<PopupPosition>();
        PinPositionBox.ItemsSource = Enum.GetValues<PinPosition>();

        // Working copies of the lists.
        _ignoredApps = new ObservableCollection<string>(settings.Current.IgnoredApps);
        _ignoredRegexes = new ObservableCollection<string>(settings.Current.IgnoredRegexes);
        IgnoredAppsList.ItemsSource = _ignoredApps;
        IgnoredRegexList.ItemsSource = _ignoredRegexes;

        LoadControls(settings.Current);
    }

    private void LoadControls(Settings s)
    {
        HotkeyRecorder.Hotkey = s.Hotkey;
        StartWithWindowsBox.IsChecked = StartupService.IsEnabled();
        PasteAutomaticallyBox.IsChecked = s.PasteAutomatically;
        PasteWithoutFormattingBox.IsChecked = s.PasteWithoutFormatting;
        SearchModeBox.SelectedItem = s.SearchMode;

        HistorySizeBox.Text = s.HistorySize.ToString();
        SaveTextBox.IsChecked = s.SaveText;
        SaveImagesBox.IsChecked = s.SaveImages;
        SaveFilesBox.IsChecked = s.SaveFiles;
        SortByBox.SelectedItem = s.SortBy;
        ClearOnExitBox.IsChecked = s.ClearOnExit;

        PopupPositionBox.SelectedItem = s.PopupPosition;
        PinPositionBox.SelectedItem = s.PinPosition;
        ShowSearchBoxBox.IsChecked = s.ShowSearchBox;
        ShowSourceAppIconBox.IsChecked = s.ShowSourceAppIcon;
        TitleMaxLengthBox.Text = s.TitleMaxLength.ToString();
        PreviewDelayBox.Text = s.PreviewDelayMs.ToString();

        RespectConcealedBox.IsChecked = s.RespectConcealedFormats;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;

        if (!TryParseRange(HistorySizeBox.Text, 1, 999, out var historySize))
        {
            ErrorText.Text = "History size must be a whole number from 1 to 999.";
            return;
        }
        if (!TryParseRange(TitleMaxLengthBox.Text, 10, 1000, out var titleMaxLength))
        {
            ErrorText.Text = "Title max length must be a whole number from 10 to 1000.";
            return;
        }
        if (!TryParseRange(PreviewDelayBox.Text, 0, 60000, out var previewDelayMs))
        {
            ErrorText.Text = "Preview delay must be a whole number of milliseconds from 0 to 60000.";
            return;
        }
        var hotkey = HotkeyRecorder.Hotkey;
        if (string.IsNullOrEmpty(hotkey))
        {
            ErrorText.Text = "Record a hotkey (it needs at least one of Ctrl, Alt, Shift or Win).";
            return;
        }
        foreach (var pattern in _ignoredRegexes)
        {
            if (!IsValidRegex(pattern, out var error))
            {
                ErrorText.Text = $"Invalid regular expression \"{pattern}\": {error}";
                return;
            }
        }

        var current = _settings.Current;
        var hotkeyChanged = !string.Equals(hotkey, current.Hotkey, StringComparison.OrdinalIgnoreCase);
        if (hotkeyChanged && !_hotkeys.Register(hotkey))
        {
            MessageBox.Show(this, "Hotkey is already in use.", "ClipWin",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var startWithWindows = StartWithWindowsBox.IsChecked == true;
        if (startWithWindows != StartupService.IsEnabled())
        {
            try
            {
                StartupService.SetEnabled(startWithWindows);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (hotkeyChanged) _hotkeys.Register(current.Hotkey); // roll back the hotkey change
                ErrorText.Text = "Could not change the startup setting: " + ex.Message;
                return;
            }
        }

        // Commit. Runtime state (Paused, popup position) is intentionally not touched.
        current.Hotkey = hotkey;
        current.StartWithWindows = startWithWindows;
        current.PasteAutomatically = PasteAutomaticallyBox.IsChecked == true;
        current.PasteWithoutFormatting = PasteWithoutFormattingBox.IsChecked == true;
        current.SearchMode = SelectedEnum(SearchModeBox, current.SearchMode);

        current.HistorySize = historySize;
        current.SaveText = SaveTextBox.IsChecked == true;
        current.SaveImages = SaveImagesBox.IsChecked == true;
        current.SaveFiles = SaveFilesBox.IsChecked == true;
        current.SortBy = SelectedEnum(SortByBox, current.SortBy);
        current.ClearOnExit = ClearOnExitBox.IsChecked == true;

        current.PopupPosition = SelectedEnum(PopupPositionBox, current.PopupPosition);
        current.PinPosition = SelectedEnum(PinPositionBox, current.PinPosition);
        current.ShowSearchBox = ShowSearchBoxBox.IsChecked == true;
        current.ShowSourceAppIcon = ShowSourceAppIconBox.IsChecked == true;
        current.TitleMaxLength = titleMaxLength;
        current.PreviewDelayMs = previewDelayMs;

        current.IgnoredApps = _ignoredApps.ToList();
        current.IgnoredRegexes = _ignoredRegexes.ToList();
        current.RespectConcealedFormats = RespectConcealedBox.IsChecked == true;

        _settings.Save();
        _store.Reapply();
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();

    private void ClearHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        _store.ClearUnpinned();
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Delete the entire clipboard history, including pinned items? This cannot be undone.",
            "ClipWin", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Yes) _store.ClearAll();
    }

    private void AddAppButton_Click(object sender, RoutedEventArgs e)
    {
        var name = IgnoredAppBox.Text.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        IgnoredAppBox.Clear();
        if (name.Length == 0) return;
        if (_ignoredApps.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
        _ignoredApps.Add(name);
    }

    private void RemoveAppButton_Click(object sender, RoutedEventArgs e)
    {
        if (IgnoredAppsList.SelectedItem is string selected) _ignoredApps.Remove(selected);
    }

    private void AddRegexButton_Click(object sender, RoutedEventArgs e)
    {
        var pattern = IgnoredRegexBox.Text.Trim();
        if (pattern.Length == 0) return;
        if (!IsValidRegex(pattern, out var error))
        {
            ErrorText.Text = $"Invalid regular expression: {error}";
            return;
        }
        ErrorText.Text = string.Empty;
        IgnoredRegexBox.Clear();
        if (_ignoredRegexes.Contains(pattern)) return;
        _ignoredRegexes.Add(pattern);
    }

    private void RemoveRegexButton_Click(object sender, RoutedEventArgs e)
    {
        if (IgnoredRegexList.SelectedItem is string selected) _ignoredRegexes.Remove(selected);
    }

    private void DigitsOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(c => !char.IsDigit(c));
    }

    private static bool TryParseRange(string text, int min, int max, out int value)
    {
        return int.TryParse(text.Trim(), out value) && value >= min && value <= max;
    }

    private static bool IsValidRegex(string pattern, out string error)
    {
        try
        {
            _ = new Regex(pattern);
            error = string.Empty;
            return true;
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static T SelectedEnum<T>(ComboBox box, T fallback) where T : struct, Enum =>
        box.SelectedItem is T value ? value : fallback;
}
