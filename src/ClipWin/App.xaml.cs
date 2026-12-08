using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using ClipWin.Services;
using ClipWin.UI;
using WinForms = System.Windows.Forms;

namespace ClipWin;

/// <summary>Composition root: single instance, services, tray icon and global hotkey.</summary>
public partial class App : Application
{
    private const string MutexName = @"Local\ClipWin.SingleInstance";
    private const string ShowEventName = @"Local\ClipWin.ShowPopup";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWait;

    private SettingsService _settings = null!;
    private HistoryStore _store = null!;
    private ClipboardMonitor _monitor = null!;
    private HotkeyManager _hotkeys = null!;
    private PopupWindow _popup = null!;
    private WinForms.NotifyIcon _tray = null!;
    private WinForms.ToolStripMenuItem _pauseItem = null!;
    private SettingsWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, MutexName, out bool isFirst);
        if (!isFirst)
        {
            // Another instance is running: ask it to open the popup and quit.
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { /* ignore */ }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => Dispatcher.BeginInvoke(() => ShowPopup(IntPtr.Zero)), null, -1, false);

        DispatcherUnhandledException += (_, args) =>
        {
            Debug.WriteLine(args.Exception);
            args.Handled = true;
        };

        _settings = new SettingsService();
        _store = new HistoryStore(_settings);
        var search = new SearchService();
        var paste = new PasteService(_store.GetImagePath);

        _popup = new PopupWindow(_store, _settings, search, paste);
        _popup.SettingsRequested += (_, _) => OpenSettings();

        _monitor = new ClipboardMonitor(_settings);
        _monitor.Captured += (_, content) => _store.Add(content);
        _monitor.Start();

        _hotkeys = new HotkeyManager();
        _hotkeys.Pressed += (_, _) => ShowPopup(GetForegroundWindow());
        if (!_hotkeys.Register(_settings.Current.Hotkey))
        {
            ShowBalloon($"Hotkey {_settings.Current.Hotkey} is already in use. Change it in Settings.");
        }

        CreateTray();
    }

    private void ShowPopup(IntPtr previous)
    {
        _popup.ShowPopup(previous);
    }

    private void CreateTray()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Open ClipWin", null, (_, _) => ShowPopup(IntPtr.Zero));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        _pauseItem = new WinForms.ToolStripMenuItem("Pause capture", null, (_, _) => TogglePause());
        menu.Items.Add(_pauseItem);
        menu.Items.Add("Ignore next copy", null, (_, _) => _monitor.IgnoreNextCopy());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Clear history", null, (_, _) => _store.ClearUnpinned());
        menu.Items.Add("Clear all (including pins)…", null, (_, _) =>
        {
            if (MessageBox.Show("Delete the whole history, including pinned items?", "ClipWin",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                _store.ClearAll();
        });
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        menu.Items.Add("About", null, (_, _) => new AboutWindow().Show());
        menu.Items.Add("Quit", null, (_, _) => Shutdown());

        _tray = new WinForms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == WinForms.MouseButtons.Left) ShowPopup(IntPtr.Zero);
        };
        UpdatePauseUi();
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        var info = GetResourceStream(new Uri("pack://application:,,,/Assets/clipwin.ico"));
        return info is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(info.Stream);
    }

    private void TogglePause()
    {
        _settings.Current.Paused = !_settings.Current.Paused;
        _settings.Save();
        UpdatePauseUi();
    }

    private void UpdatePauseUi()
    {
        bool paused = _settings.Current.Paused;
        _pauseItem.Text = paused ? "Resume capture" : "Pause capture";
        _tray.Text = paused ? "ClipWin (paused)" : $"ClipWin — {_settings.Current.Hotkey}";
    }

    private void OpenSettings()
    {
        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_settings, _hotkeys, _store);
        _settingsWindow.Closed += (_, _) => { _settingsWindow = null; UpdatePauseUi(); };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ShowBalloon(string text)
    {
        // Tray may not exist yet during startup; defer until it does.
        Dispatcher.BeginInvoke(() => _tray?.ShowBalloonTip(5000, "ClipWin", text, WinForms.ToolTipIcon.Warning),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _popup?.CloseForExit();
        _hotkeys?.Dispose();
        _monitor?.Dispose();
        if (_store is not null)
        {
            if (_settings.Current.ClearOnExit) _store.ClearUnpinned();
            _store.Flush();
        }
        _showWait?.Unregister(null);
        _showEvent?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
