using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ClipWin.Models;
using ClipWin.Services;
using Microsoft.Win32;

namespace ClipWin.UI;

public partial class PopupWindow : Window
{
    private readonly IHistoryStore _store;
    private readonly ISettingsService _settings;
    private readonly ISearchService _search;
    private readonly IPasteService _paste;

    private readonly List<HistoryRowViewModel> _rows = [];
    private IntPtr _previousWindow;
    private bool _activatedSinceShow;
    private bool _allowClose;
    private bool _suppressSearchChanged;

    public event EventHandler? SettingsRequested;

    public PopupWindow(IHistoryStore store, ISettingsService settings, ISearchService search, IPasteService paste)
    {
        _store = store;
        _settings = settings;
        _search = search;
        _paste = paste;
        InitializeComponent();
        ToolTipService.SetShowDuration(List, 600000);
        _store.Changed += (_, _) => { if (IsVisible) Refresh(false); };
    }

    // ---------------------------------------------------------------- show / hide

    public void ShowPopup(IntPtr previousForegroundWindow)
    {
        if (IsVisible) { HidePopup(); return; }

        _previousWindow = previousForegroundWindow;
        ApplyTheme();
        ApplyLayoutSettings();
        ToolTipService.SetInitialShowDelay(List, Math.Max(0, _settings.Current.PreviewDelayMs));

        _suppressSearchChanged = true;
        SearchBox.Text = "";
        Placeholder.Visibility = Visibility.Visible;
        _suppressSearchChanged = false;
        Refresh(true);

        _activatedSinceShow = false;
        PositionWindow();
        Show();
        PositionWindow(); // re-run now that the real per-monitor DPI is known
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) PopupNative.SetForegroundWindow(hwnd);
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        Dispatcher.BeginInvoke(() => { SearchBox.Focus(); Keyboard.Focus(SearchBox); },
            System.Windows.Threading.DispatcherPriority.Input);
    }

    private void HidePopup()
    {
        if (!IsVisible) return;
        var s = _settings.Current;
        if (!double.IsNaN(Left) && !double.IsNaN(Top) && (s.LastPopupLeft != Left || s.LastPopupTop != Top))
        {
            s.LastPopupLeft = Left;
            s.LastPopupTop = Top;
            try { _settings.Save(); } catch { }
        }
        Hide();
    }

    /// <summary>Lets the window really close (call on app exit).</summary>
    public void CloseForExit()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            HidePopup();
        }
        base.OnClosing(e);
    }

    private void Window_Activated(object? sender, EventArgs e) => _activatedSinceShow = true;

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_activatedSinceShow && IsVisible) HidePopup();
    }

    // ---------------------------------------------------------------- theme / layout

    private void ApplyTheme()
    {
        var light = true;
        try
        {
            var v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1);
            if (v is int i) light = i != 0;
        }
        catch { }

        void Set(string key, string color) =>
            Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));

        if (light)
        {
            Set("BgBrush", "#FAFAFA"); Set("FgBrush", "#1F1F1F"); Set("MutedBrush", "#707070");
            Set("BorderBrushX", "#D6D6D6"); Set("SelBrush", "#CCE4F7"); Set("HoverBrush", "#EDEDED");
            Set("InputBrush", "#EFEFEF"); Set("AccentBrush", "#0067C0");
        }
        else
        {
            Set("BgBrush", "#2B2B2B"); Set("FgBrush", "#F2F2F2"); Set("MutedBrush", "#A0A0A0");
            Set("BorderBrushX", "#444444"); Set("SelBrush", "#0F4A7A"); Set("HoverBrush", "#383838");
            Set("InputBrush", "#383838"); Set("AccentBrush", "#60CDFF");
        }
    }

    private void ApplyLayoutSettings()
    {
        var show = _settings.Current.ShowSearchBox;
        SearchHost.Height = show ? double.NaN : 0;
        SearchHost.Margin = show ? new Thickness(8, 8, 8, 4) : new Thickness(0);
        SearchBox.Opacity = show ? 1 : 0;
    }

    private void PositionWindow()
    {
        var s = _settings.Current;
        var dpi = VisualTreeHelper.GetDpi(this);
        var scale = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;

        PopupNative.GetCursorPos(out var cur);
        var anchor = cur;
        var mode = s.PopupPosition;
        if (mode == PopupPosition.LastPosition && (double.IsNaN(s.LastPopupLeft) || double.IsNaN(s.LastPopupTop)))
            mode = PopupPosition.Center;
        if (mode == PopupPosition.LastPosition)
            anchor = new PopupNative.POINT { X = (int)(s.LastPopupLeft * scale), Y = (int)(s.LastPopupTop * scale) };

        var hMon = PopupNative.MonitorFromPoint(anchor, PopupNative.MONITOR_DEFAULTTONEAREST);
        var mi = new PopupNative.MONITORINFO { cbSize = Marshal.SizeOf<PopupNative.MONITORINFO>() };
        PopupNative.RECT work;
        if (hMon != IntPtr.Zero && PopupNative.GetMonitorInfo(hMon, ref mi)) work = mi.rcWork;
        else
        {
            work = new PopupNative.RECT
            {
                Left = 0, Top = 0,
                Right = (int)(SystemParameters.WorkArea.Right * scale),
                Bottom = (int)(SystemParameters.WorkArea.Bottom * scale),
            };
        }

        var workW = (work.Right - work.Left) / scale;
        var workH = (work.Bottom - work.Top) / scale;
        if (Height > workH) Height = workH;
        if (Width > workW) Width = workW;
        var wPx = (int)Math.Round(Width * scale);
        var hPx = (int)Math.Round(Height * scale);

        int x, y;
        switch (mode)
        {
            case PopupPosition.Center:
                x = work.Left + (work.Right - work.Left - wPx) / 2;
                y = work.Top + (work.Bottom - work.Top - hPx) / 2;
                break;
            case PopupPosition.LastPosition:
                x = anchor.X; y = anchor.Y;
                break;
            default:
                x = cur.X; y = cur.Y;
                break;
        }
        x = Math.Max(work.Left, Math.Min(x, work.Right - wPx));
        y = Math.Max(work.Top, Math.Min(y, work.Bottom - hPx));
        Left = x / scale;
        Top = y / scale;
    }

    // ---------------------------------------------------------------- list

    private string Query => SearchBox.Text ?? "";

    private void Refresh(bool resetSelection)
    {
        var s = _settings.Current;
        var prevItem = (List.SelectedItem as HistoryRowViewModel)?.Item;
        var prevIndex = List.SelectedIndex;

        IReadOnlyList<SearchResult> results;
        try { results = _search.Search(_store.Items, Query, s.SearchMode); }
        catch { results = []; }

        var rows = results.Select(r => new HistoryRowViewModel(r, s, _store.GetImagePath)).ToList();
        var pins = rows.Where(r => r.Item.IsPinned).ToList();
        var others = rows.Where(r => !r.Item.IsPinned).ToList();
        var ordered = new List<HistoryRowViewModel>(rows.Count);
        if (s.PinPosition == PinPosition.Top) { ordered.AddRange(pins); ordered.AddRange(others); }
        else { ordered.AddRange(others); ordered.AddRange(pins); }

        for (var i = 1; i < ordered.Count; i++)
            if (ordered[i].Item.IsPinned != ordered[i - 1].Item.IsPinned) ordered[i].StartsSecondGroup = true;

        var n = 0;
        foreach (var r in ordered)
        {
            if (r.Item.IsPinned) r.Shortcut = "Ctrl+" + char.ToUpperInvariant(r.Item.Pin!.Value);
            else if (n < 9) { n++; r.Number = n; r.Shortcut = "Ctrl+" + n; }
        }

        _rows.Clear();
        _rows.AddRange(ordered);
        List.ItemsSource = ordered;
        EmptyText.Visibility = ordered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var idx = 0;
        if (!resetSelection && ordered.Count > 0)
        {
            idx = prevItem is null ? 0 : ordered.FindIndex(r => ReferenceEquals(r.Item, prevItem));
            if (idx < 0) idx = Math.Min(Math.Max(prevIndex, 0), ordered.Count - 1);
        }
        SelectIndex(ordered.Count == 0 ? -1 : idx);
    }

    private void SelectIndex(int index)
    {
        if (_rows.Count == 0) { List.SelectedIndex = -1; return; }
        index = Math.Max(0, Math.Min(index, _rows.Count - 1));
        List.SelectedIndex = index;
        List.ScrollIntoView(_rows[index]);
    }

    private void MoveSelection(int delta)
    {
        if (_rows.Count == 0) return;
        var cur = List.SelectedIndex;
        if (cur < 0) cur = delta > 0 ? -1 : _rows.Count;
        SelectIndex(cur + delta);
    }

    private HistoryRowViewModel? Selected => List.SelectedItem as HistoryRowViewModel;

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        Placeholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (_suppressSearchChanged || !IsVisible) return;
        Refresh(true);
    }

    // ---------------------------------------------------------------- actions

    private async void Select(HistoryItem item, bool plainTextOnly, bool pasteIntoApp)
    {
        var target = _previousWindow;
        try
        {
            _paste.CopyToClipboard(item, plainTextOnly);
            HidePopup();
            if (pasteIntoApp) await _paste.PasteIntoAsync(target);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("ClipWin paste failed: " + ex);
        }
    }

    private void SelectRow(HistoryRowViewModel row, bool invertPaste, bool forcePlain = false, bool forcePaste = false)
    {
        var s = _settings.Current;
        var paste = forcePaste || (invertPaste ? !s.PasteAutomatically : s.PasteAutomatically);
        var plain = forcePlain || s.PasteWithoutFormatting;
        Select(row.Item, plain, paste);
    }

    private void TogglePin(HistoryRowViewModel row) => _store.TogglePin(row.Item);

    private void DeleteRow(HistoryRowViewModel row) => _store.Delete(row.Item);

    private static int DigitOf(Key k) => k switch
    {
        >= Key.D1 and <= Key.D9 => k - Key.D0,
        >= Key.NumPad1 and <= Key.NumPad9 => k - Key.NumPad0,
        _ => 0,
    };

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key,
        };
        var mods = Keyboard.Modifiers;
        var ctrl = mods.HasFlag(ModifierKeys.Control);
        var alt = mods.HasFlag(ModifierKeys.Alt);
        var shift = mods.HasFlag(ModifierKeys.Shift);
        var handled = true;

        if (key == Key.Escape && mods == ModifierKeys.None)
        {
            if (!string.IsNullOrEmpty(SearchBox.Text)) SearchBox.Text = "";
            else HidePopup();
        }
        else if (key == Key.Up && !ctrl && !alt) MoveSelection(-1);
        else if (key == Key.Down && !ctrl && !alt) MoveSelection(1);
        else if (key == Key.P && ctrl && !alt && !shift) MoveSelection(-1);
        else if (key == Key.N && ctrl && !alt && !shift) MoveSelection(1);
        else if (key == Key.PageUp && !ctrl && !alt) MoveSelection(-10);
        else if (key == Key.PageDown && !ctrl && !alt) MoveSelection(10);
        else if (key == Key.Home && mods == ModifierKeys.None && string.IsNullOrEmpty(SearchBox.Text)) SelectIndex(0);
        else if (key == Key.End && mods == ModifierKeys.None && string.IsNullOrEmpty(SearchBox.Text)) SelectIndex(_rows.Count - 1);
        else if ((key == Key.Enter || key == Key.Return) && !ctrl)
        {
            if (Selected is { } row)
            {
                if (alt) SelectRow(row, invertPaste: true);
                else if (shift) SelectRow(row, invertPaste: false, forcePlain: true, forcePaste: true);
                else SelectRow(row, invertPaste: false);
            }
        }
        else if (key == Key.OemComma && ctrl && !alt)
        {
            HidePopup();
            SettingsRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (DigitOf(key) is var d and > 0 && (ctrl ^ alt))
        {
            var row = _rows.FirstOrDefault(r => r.Number == d);
            if (row is not null)
            {
                if (alt) SelectRow(row, invertPaste: false, forcePaste: true);
                else SelectRow(row, invertPaste: false);
            }
        }
        else if (key == Key.P && alt && !ctrl)
        {
            if (Selected is { } row) TogglePin(row);
        }
        else if (key == Key.Delete && alt && !ctrl)
        {
            if (Selected is { } row) DeleteRow(row);
        }
        else if (ctrl && !alt && key >= Key.A && key <= Key.Z)
        {
            var letter = char.ToLowerInvariant((char)('a' + (key - Key.A)));
            var row = _rows.FirstOrDefault(r => r.Item.Pin == letter);
            if (row is not null) SelectRow(row, invertPaste: false);
            else handled = false;
        }
        else handled = false;

        if (handled) e.Handled = true;
    }

    private void Window_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!SearchBox.IsKeyboardFocused)
        {
            SearchBox.Focus();
            Keyboard.Focus(SearchBox);
        }
    }

    // ---------------------------------------------------------------- mouse

    private void Row_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: HistoryRowViewModel row })
        {
            e.Handled = true;
            SelectRow(row, invertPaste: false);
        }
    }

    private void Row_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem { DataContext: HistoryRowViewModel row } li) return;
        e.Handled = true;
        List.SelectedItem = row;

        MenuItem Mi(string header, Action a)
        {
            var m = new MenuItem { Header = header };
            m.Click += (_, _) => a();
            return m;
        }

        var menu = new ContextMenu
        {
            Background = (Brush)Resources["BgBrush"],
            Foreground = (Brush)Resources["FgBrush"],
            BorderBrush = (Brush)Resources["BorderBrushX"],
            PlacementTarget = li,
        };
        menu.Items.Add(Mi("Copy", () => Select(row.Item, _settings.Current.PasteWithoutFormatting, false)));
        menu.Items.Add(Mi("Paste", () => Select(row.Item, _settings.Current.PasteWithoutFormatting, true)));
        menu.Items.Add(Mi("Paste as plain text", () => Select(row.Item, true, true)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Mi(row.Item.IsPinned ? "Unpin" : "Pin", () => TogglePin(row)));
        menu.Items.Add(Mi("Delete", () => DeleteRow(row)));
        menu.Closed += (_, _) => { if (IsVisible) { SearchBox.Focus(); } };
        menu.IsOpen = true;
    }

    // ---------------------------------------------------------------- preview tooltip

    private void Row_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is not Grid { DataContext: HistoryRowViewModel row, ToolTip: ToolTip tip }) return;
        if (ReferenceEquals(tip.Tag, row)) return;
        tip.Tag = row;
        tip.Background = (Brush)Resources["BgBrush"];
        tip.Foreground = (Brush)Resources["FgBrush"];
        tip.BorderBrush = (Brush)Resources["BorderBrushX"];
        tip.Padding = new Thickness(10);

        var item = row.Item;
        var panel = new StackPanel { MaxWidth = 600 };
        var muted = (Brush)Resources["MutedBrush"];

        if (item.IsImage && row.LoadImage(380) is { } img)
        {
            panel.Children.Add(new Image { Source = img, MaxWidth = 580, MaxHeight = 380, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
        }
        else if (item.IsFiles)
        {
            var files = item.FilePaths!;
            var shown = files.Take(25).ToList();
            var text = string.Join(Environment.NewLine, shown);
            if (files.Count > shown.Count) text += Environment.NewLine + $"… and {files.Count - shown.Count} more";
            panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxHeight = 380 });
        }
        else
        {
            var text = item.Text ?? item.Title;
            if (text.Length > 2000) text = text[..2000] + "…";
            panel.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 380,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        var meta = $"{(string.IsNullOrEmpty(item.SourceApp) ? "Unknown app" : item.SourceApp)} · First copied {item.FirstCopiedAt:g} · Last copied {item.LastCopiedAt:g} · Copies {item.NumberOfCopies}";
        panel.Children.Add(new TextBlock { Text = meta, FontSize = 11, Foreground = muted, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap });
        tip.Content = new Border { MaxWidth = 600, MaxHeight = 400, Child = panel };
    }
}

internal static class PopupNative
{
    public const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
}
