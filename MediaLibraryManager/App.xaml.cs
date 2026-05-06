using System.Runtime.InteropServices;
using System.Windows;
using MediaLibraryManager.Data;
using MediaLibraryManager.Models;
using MediaLibraryManager.Services;
using MediaLibraryManager.ViewModels;

namespace MediaLibraryManager;

public partial class App : System.Windows.Application
{
    private static System.Threading.Mutex? _singleInstanceMutex;

    private MainViewModel? _viewModel;
    private IndexingService? _indexer;
    private FileWatcherService? _watcher;
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private MainWindow? _mainWindow;

    // Top-level submenu items kept so we can repopulate them on each menu open
    private System.Windows.Forms.ToolStripMenuItem? _musicMenuItem;
    private System.Windows.Forms.ToolStripMenuItem? _videoMenuItem;

    // Win32 helpers for bringing the existing instance to the foreground
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    private const int SW_RESTORE = 9;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // ── Single-instance guard ────────────────────────────────────────────
        _singleInstanceMutex = new System.Threading.Mutex(
            initiallyOwned: true,
            name: "MediaLibraryManager_SingleInstance",
            out bool createdNew);

        if (!createdNew)
        {
            // Another instance is already running — bring its window to front.
            var current = System.Diagnostics.Process.GetCurrentProcess();
            foreach (var other in System.Diagnostics.Process.GetProcessesByName(current.ProcessName))
            {
                if (other.Id == current.Id) continue;
                var hwnd = other.MainWindowHandle;
                if (hwnd != IntPtr.Zero)
                {
                    ShowWindow(hwnd, SW_RESTORE);
                    SetForegroundWindow(hwnd);
                }
                break;
            }
            Shutdown();
            return;
        }

        // All services share the same factory so each operation gets a fresh context
        Func<MediaLibraryContext> ctxFactory = () => new MediaLibraryContext();

        // Ensure the database file and base schema exist
        using (var ctx = ctxFactory())
            ctx.Database.EnsureCreated();

        // Add any columns introduced after the initial release (preserves existing data)
        var dbPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MediaLibraryManager", "library.db");
        DatabaseMigrator.Migrate(dbPath);

        var settingsService = new SettingsService(ctxFactory);
        var libraryService = new LibraryService(ctxFactory);
        _indexer = new IndexingService(ctxFactory, settingsService);
        _watcher = new FileWatcherService(ctxFactory, _indexer);
        _viewModel = new MainViewModel(libraryService, _indexer, _watcher, settingsService);

        SetupTrayIcon();

        _mainWindow = new MainWindow(_viewModel, settingsService);
        _mainWindow.Show();

        await _viewModel.InitializeAsync(_watcher);
    }

    private void SetupTrayIcon()
    {
        // Load the application icon from the embedded resource
        System.Drawing.Icon appIcon;
        var iconUri = new Uri("pack://application:,,,/Assets/MediaLibraryManager.ico");
        using (var stream = GetResourceStream(iconUri)?.Stream)
            appIcon = stream != null ? new System.Drawing.Icon(stream) : System.Drawing.SystemIcons.Application;

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "Media Library Manager",
            Icon = appIcon,
            Visible = true
        };

        _musicMenuItem = new System.Windows.Forms.ToolStripMenuItem("🎵 Music");
        _videoMenuItem = new System.Windows.Forms.ToolStripMenuItem("🎬 Video");

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open Media Library Manager", null, (_, _) => ShowMainWindow());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(_musicMenuItem);
        menu.Items.Add(_videoMenuItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Scan Now", null, async (_, _) =>
        {
            if (_viewModel != null) await _viewModel.ScanNowAsync();
        });
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());

        // Rebuild the Music/Video submenus each time the menu is opened so
        // the tag list always reflects the current library state.
        menu.Opening += (_, _) => RebuildMediaMenus();

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                // Reflect the private ShowContextMenu method via reflection
                // (NotifyIcon has no public API for programmatic show on left-click)
                var mi = _trayIcon.GetType()
                    .GetMethod("ShowContextMenu",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                mi?.Invoke(_trayIcon, null);
            }
        };
    }

    /// <summary>
    /// Rebuilds the Music and Video submenu items from the current ViewModel tag lists.
    /// Called just before the tray context menu is shown.
    /// </summary>
    private void RebuildMediaMenus()
    {
        if (_viewModel == null || _musicMenuItem == null || _videoMenuItem == null) return;
        BuildMediaSubmenu(_musicMenuItem, _viewModel.MusicTags, MediaType.Music);
        BuildMediaSubmenu(_videoMenuItem, _viewModel.VideoTags, MediaType.Video);
    }

    /// <summary>
    /// Clears and repopulates <paramref name="parent"/> with:
    ///   ▶ Play All (Linear)
    ///   🔀 Play All (Shuffle)
    ///   ──────── (separator, only when tags exist)
    ///   Tag1 ▶ ▶ Play Linear / 🔀 Shuffle
    ///   Tag2 ▶ …
    /// </summary>
    private void BuildMediaSubmenu(
        System.Windows.Forms.ToolStripMenuItem parent,
        System.Collections.ObjectModel.ObservableCollection<string> tags,
        MediaType mediaType)
    {
        parent.DropDownItems.Clear();

        parent.DropDownItems.Add("▶  Play All (Linear)", null,
            (_, _) => _viewModel?.PlayByTagFromTray(mediaType, null, false));
        parent.DropDownItems.Add("🔀  Play All (Shuffle)", null,
            (_, _) => _viewModel?.PlayByTagFromTray(mediaType, null, true));

        // tags[0] is always "(All)" sentinel — skip it; everything else is a real tag
        var realTags = tags.Skip(1).ToList();
        if (realTags.Count == 0) return;

        parent.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());

        foreach (var tag in realTags)
        {
            var tagCapture = tag;   // capture for closure
            var sub = new System.Windows.Forms.ToolStripMenuItem(tagCapture);
            sub.DropDownItems.Add("▶  Play Linear", null,
                (_, _) => _viewModel?.PlayByTagFromTray(mediaType, tagCapture, false));
            sub.DropDownItems.Add("🔀  Shuffle", null,
                (_, _) => _viewModel?.PlayByTagFromTray(mediaType, tagCapture, true));
            parent.DropDownItems.Add(sub);
        }
    }

    private void ShowMainWindow()
    {
        Dispatcher.Invoke(() =>
        {
            if (_mainWindow == null) return;
            _mainWindow.Show();
            _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
        });
    }

    private void ExitApp()
    {
        _trayIcon?.Dispose();
        _indexer?.Dispose();
        _watcher?.Dispose();
        Dispatcher.Invoke(Shutdown);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIcon?.Dispose();
        _indexer?.Dispose();
        _watcher?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
