using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using MediaLibraryManager.Models;
using MediaLibraryManager.Services;
using WpfApplication = System.Windows.Application;
using WpfMessageBox = System.Windows.MessageBox;

namespace MediaLibraryManager.ViewModels;

public class MainViewModel : INotifyPropertyChanged
{
    private readonly LibraryService _library;
    private readonly IndexingService _indexer;
    private readonly FileWatcherService _watcher;
    private readonly SettingsService _settings;
    private readonly PlaylistService _playlist;

    // ── Observable collections ────────────────────────────────────────────────
    public ObservableCollection<MediaFile> MusicFiles { get; } = new();
    public ObservableCollection<MediaFile> VideoFiles { get; } = new();
    public ObservableCollection<MonitoredFolder> MonitoredFolders { get; } = new();

    // Full unfiltered lists for search / playlist generation
    private List<MediaFile> _allMusic = new();
    private List<MediaFile> _allVideo = new();

    // ── Tag filter data ───────────────────────────────────────────────────────
    /// <summary>Distinct tags for music folders, prefixed with "(All)".</summary>
    public ObservableCollection<string> MusicTags { get; } = new();
    /// <summary>Distinct tags for video folders, prefixed with "(All)".</summary>
    public ObservableCollection<string> VideoTags { get; } = new();

    private const string AllTagsSentinel = "(All)";

    private string _selectedMusicTag = AllTagsSentinel;
    public string SelectedMusicTag
    {
        get => _selectedMusicTag;
        set
        {
            if (_selectedMusicTag == value) return;
            _selectedMusicTag = value;
            OnPropertyChanged();
            ApplyMusicFilter();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private string _selectedVideoTag = AllTagsSentinel;
    public string SelectedVideoTag
    {
        get => _selectedVideoTag;
        set
        {
            if (_selectedVideoTag == value) return;
            _selectedVideoTag = value;
            OnPropertyChanged();
            ApplyVideoFilter();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    // ── Status ────────────────────────────────────────────────────────────────
    private string _statusText = "Initializing…";
    public string StatusText { get => _statusText; set => Set(ref _statusText, value); }

    private bool _isIndexing;
    public bool IsIndexing { get => _isIndexing; set => Set(ref _isIndexing, value); }

    private int _indexingProgress;
    public int IndexingProgress { get => _indexingProgress; set => Set(ref _indexingProgress, value); }

    private int _indexingTotal = 1;
    public int IndexingTotal { get => _indexingTotal; set => Set(ref _indexingTotal, value); }

    // ── Counts ────────────────────────────────────────────────────────────────
    public int MusicCount => MusicFiles.Count;
    public int VideoCount => VideoFiles.Count;

    // ── Search ────────────────────────────────────────────────────────────────
    private string _searchMusic = "";
    public string SearchMusic
    {
        get => _searchMusic;
        set { _searchMusic = value; OnPropertyChanged(); ApplyMusicFilter(); }
    }

    private string _searchVideo = "";
    public string SearchVideo
    {
        get => _searchVideo;
        set { _searchVideo = value; OnPropertyChanged(); ApplyVideoFilter(); }
    }

    // ── Selection ─────────────────────────────────────────────────────────────
    private MonitoredFolder? _selectedFolder;
    public MonitoredFolder? SelectedFolder
    {
        get => _selectedFolder;
        set { _selectedFolder = value; OnPropertyChanged(); CommandManager.InvalidateRequerySuggested(); }
    }

    // ── Settings properties ───────────────────────────────────────────────────
    private string _vlcPath = "";
    public string VlcPath { get => _vlcPath; set => Set(ref _vlcPath, value); }

    private int _scanInterval = 15;
    public int ScanInterval { get => _scanInterval; set => Set(ref _scanInterval, value); }

    private string _musicExtensions = "";
    public string MusicExtensions { get => _musicExtensions; set => Set(ref _musicExtensions, value); }

    private string _videoExtensions = "";
    public string VideoExtensions { get => _videoExtensions; set => Set(ref _videoExtensions, value); }

    private bool _minimizeToTray = true;
    public bool MinimizeToTray { get => _minimizeToTray; set => Set(ref _minimizeToTray, value); }

    // ── Commands ──────────────────────────────────────────────────────────────
    public AsyncRelayCommand ScanNowCommand { get; }
    public AsyncRelayCommand AddFolderCommand { get; }
    public AsyncRelayCommand EditFolderCommand { get; }
    public AsyncRelayCommand RemoveFolderCommand { get; }
    public AsyncRelayCommand GenerateMusicPlaylistCommand { get; }
    public AsyncRelayCommand GenerateVideoPlaylistCommand { get; }
    public AsyncRelayCommand PlaySelectedMusicCommand { get; }
    public AsyncRelayCommand PlaySelectedVideoCommand { get; }
    public RelayCommand SaveSettingsCommand { get; }
    public RelayCommand OpenFileLocationCommand { get; }

    public MainViewModel(
        LibraryService library,
        IndexingService indexer,
        FileWatcherService watcher,
        SettingsService settings)
    {
        _library = library;
        _indexer = indexer;
        _watcher = watcher;
        _settings = settings;
        _playlist = new PlaylistService(settings);

        ScanNowCommand = new AsyncRelayCommand(ScanNowAsync, () => !IsIndexing);
        AddFolderCommand = new AsyncRelayCommand(AddFolderAsync);
        EditFolderCommand = new AsyncRelayCommand(
            _ => EditFolderAsync(),
            _ => SelectedFolder != null);
        RemoveFolderCommand = new AsyncRelayCommand(
            _ => RemoveFolderAsync(),
            _ => SelectedFolder != null);
        GenerateMusicPlaylistCommand = new AsyncRelayCommand(
            p => GeneratePlaylistAsync(MusicFiles.ToList(), p?.ToString() == "shuffle"),
            _ => MusicFiles.Count > 0);
        GenerateVideoPlaylistCommand = new AsyncRelayCommand(
            p => GeneratePlaylistAsync(VideoFiles.ToList(), p?.ToString() == "shuffle"),
            _ => VideoFiles.Count > 0);
        PlaySelectedMusicCommand = new AsyncRelayCommand(
            p => PlaySelectedAsync(p as IList<MediaFile>));
        PlaySelectedVideoCommand = new AsyncRelayCommand(
            p => PlaySelectedAsync(p as IList<MediaFile>));
        SaveSettingsCommand = new RelayCommand(SaveSettings);
        OpenFileLocationCommand = new RelayCommand(
            p => OpenFileLocation(p as MediaFile));

        // Subscribe to indexer events — marshal back to UI thread
        _indexer.StatusChanged += text =>
            RunOnUi(() => StatusText = text);
        _indexer.ProgressChanged += (c, t) =>
            RunOnUi(() => { IndexingProgress = c; IndexingTotal = t; IsIndexing = c < t; });
        _indexer.IndexingCompleted += () =>
            RunOnUi(async () =>
            {
                IsIndexing = false;
                await RefreshLibraryAsync();
            });
    }

    // ── Initialisation ────────────────────────────────────────────────────────

    public async Task InitializeAsync(FileWatcherService watcher)
    {
        LoadSettings();
        await RefreshFoldersAsync();
        await RefreshLibraryAsync();
        await watcher.StartAsync();

        // After each periodic scan, restart watchers so that shares which came
        // back online get a fresh FileSystemWatcher.
        _indexer.StartPeriodicScan(onScanComplete: () => watcher.StartAsync());

        // Kick off an initial scan if the library is empty — fire-and-forget so
        // the window is immediately interactive while scanning runs in background.
        if (_allMusic.Count == 0 && _allVideo.Count == 0 && MonitoredFolders.Count > 0)
            FireAndForgetScan();
        else
            StatusText = BuildReadyText();
    }

    // ── Scanning ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Full foreground scan — awaited by the Scan Now button.
    /// </summary>
    public async Task ScanNowAsync()
    {
        IsIndexing = true;
        StatusText = "Starting scan…";
        await _indexer.ScanAllFoldersAsync();
        await RefreshLibraryAsync();
        await RefreshFoldersAsync();
    }

    /// <summary>
    /// Fires a scan without blocking the caller.  Any exception is swallowed
    /// and reflected in StatusText so the UI stays responsive.
    /// </summary>
    private void FireAndForgetScan()
    {
        _ = Task.Run(async () =>
        {
            try   { await _indexer.ScanAllFoldersAsync(); }
            catch (Exception ex)
            {
                RunOnUi(() => StatusText = $"Scan error: {ex.Message}");
            }
        });
    }

    // ── Data refresh ──────────────────────────────────────────────────────────

    private async Task RefreshLibraryAsync()
    {
        _allMusic = await _library.GetMusicFilesAsync();
        _allVideo = await _library.GetVideoFilesAsync();
        RunOnUi(() =>
        {
            RefreshTags();
            ApplyMusicFilter();
            ApplyVideoFilter();
            StatusText = BuildReadyText();
            CommandManager.InvalidateRequerySuggested();
        });
    }

    private async Task RefreshFoldersAsync()
    {
        var folders = await _library.GetMonitoredFoldersAsync();
        RunOnUi(() =>
        {
            MonitoredFolders.Clear();
            foreach (var f in folders) MonitoredFolders.Add(f);
        });
    }

    // ── Filtering ─────────────────────────────────────────────────────────────

    private void ApplyMusicFilter()
    {
        var q = _searchMusic.Trim();
        var filtered = _allMusic.AsEnumerable();

        if (_selectedMusicTag != AllTagsSentinel)
            filtered = filtered.Where(f => f.Tags.Contains(_selectedMusicTag, StringComparer.OrdinalIgnoreCase));

        if (!string.IsNullOrEmpty(q))
            filtered = filtered.Where(f =>
                ContainsCI(f.Title, q) || ContainsCI(f.Artist, q) ||
                ContainsCI(f.Album, q) || ContainsCI(f.FileName, q));

        Sync(MusicFiles, filtered.ToList());
        OnPropertyChanged(nameof(MusicCount));
    }

    private void ApplyVideoFilter()
    {
        var q = _searchVideo.Trim();
        var filtered = _allVideo.AsEnumerable();

        if (_selectedVideoTag != AllTagsSentinel)
            filtered = filtered.Where(f => f.Tags.Contains(_selectedVideoTag, StringComparer.OrdinalIgnoreCase));

        if (!string.IsNullOrEmpty(q))
            filtered = filtered.Where(f => ContainsCI(f.Title, q) || ContainsCI(f.FileName, q));

        Sync(VideoFiles, filtered.ToList());
        OnPropertyChanged(nameof(VideoCount));
    }

    /// <summary>
    /// Rebuilds the tag dropdown lists from the current in-memory library.
    /// Called on the UI thread from RefreshLibraryAsync.
    /// </summary>
    private void RefreshTags()
    {
        static void Rebuild(
            ObservableCollection<string> col,
            IEnumerable<string?> source,
            ref string selected)
        {
            var tags = source
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t)
                .ToList();

            col.Clear();
            col.Add(AllTagsSentinel);
            foreach (var t in tags) col.Add(t!);

            // Keep the current selection if it still exists; otherwise reset to All
            if (!col.Contains(selected))
                selected = AllTagsSentinel;
        }

        Rebuild(MusicTags, _allMusic.SelectMany(f => f.Tags), ref _selectedMusicTag);
        OnPropertyChanged(nameof(SelectedMusicTag));

        Rebuild(VideoTags, _allVideo.SelectMany(f => f.Tags), ref _selectedVideoTag);
        OnPropertyChanged(nameof(SelectedVideoTag));
    }

    // ── Folder management ─────────────────────────────────────────────────────

    private async Task AddFolderAsync()
    {
        // Show Windows folder-browser dialog (WinForms)
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Select a folder to add to the media library",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        // Show type / recurse dialog
        var typeDialog = new AddFolderWindow(dialog.SelectedPath)
        {
        Owner = WpfApplication.Current.MainWindow
        };
        if (typeDialog.ShowDialog() != true) return;

        await _library.AddMonitoredFolderAsync(
            dialog.SelectedPath,
            typeDialog.SelectedMediaType,
            typeDialog.RecurseSubfolders,
            typeDialog.FolderTag);

        await RefreshFoldersAsync();
        await _watcher.StartAsync();

        // Kick off scan in the background — the dialog closes and the button
        // re-enables immediately so the user can add more folders while scanning.
        FireAndForgetScan();
    }

    private async Task EditFolderAsync()
    {
        if (SelectedFolder == null) return;

        var dialog = new AddFolderWindow(SelectedFolder)
        {
            Owner = WpfApplication.Current.MainWindow
        };
        if (dialog.ShowDialog() != true) return;

        await _library.UpdateMonitoredFolderAsync(
            SelectedFolder.Id,
            dialog.SelectedMediaType,
            dialog.RecurseSubfolders,
            dialog.FolderTag);

        await RefreshFoldersAsync();
        await RefreshLibraryAsync();
    }

    private async Task RemoveFolderAsync()
    {
        if (SelectedFolder == null) return;
        var result = WpfMessageBox.Show(
            $"Remove '{SelectedFolder.FolderPath}' from the monitored folders?\n\nAll indexed entries from this folder will be removed.",
            "Remove Folder",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;

        await _library.RemoveMonitoredFolderAsync(SelectedFolder.Id);
        SelectedFolder = null;
        await RefreshFoldersAsync();
        await RefreshLibraryAsync();
        await _watcher.StartAsync();
    }

    // ── Playlist ──────────────────────────────────────────────────────────────

    private async Task GeneratePlaylistAsync(IEnumerable<MediaFile> files, bool shuffle)
    {
        try
        {
            await _playlist.OpenInVlcAsync(files, shuffle);
            StatusText = $"Opened {(shuffle ? "shuffled" : "linear")} playlist in VLC.";
        }
        catch (FileNotFoundException ex)
        {
            WpfMessageBox.Show(ex.Message, "VLC Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show($"Could not open playlist:\n{ex.Message}", "Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public async Task PlaySelectedAsync(IList<MediaFile>? selected, bool shuffle = false)
    {
        if (selected == null || selected.Count == 0) return;
        await GeneratePlaylistAsync(selected, shuffle);
    }

    /// <summary>
    /// Called from the system tray context menu. Dispatches back to the WPF UI thread,
    /// filters by media type and optional tag (null = all), then opens VLC.
    /// </summary>
    public void PlayByTagFromTray(MediaType mediaType, string? tag, bool shuffle)
    {
        WpfApplication.Current?.Dispatcher.InvokeAsync(async () =>
        {
            var source = mediaType == MediaType.Music ? _allMusic : _allVideo;
            var files = string.IsNullOrEmpty(tag)
                ? (IEnumerable<MediaFile>)source
                : source.Where(f => f.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
            await GeneratePlaylistAsync(files, shuffle);
        });
    }

    // ── File location ─────────────────────────────────────────────────────────

    private static void OpenFileLocation(MediaFile? file)
    {
        if (file == null) return;
        try
        {
            System.Diagnostics.Process.Start("explorer.exe",
                $"/select,\"{file.FilePath}\"");
        }
        catch { /* not critical */ }
    }

    // ── Settings ──────────────────────────────────────────────────────────────

    private void LoadSettings()
    {
        VlcPath = _settings.VlcPath;
        ScanInterval = _settings.ScanIntervalMinutes;
        MusicExtensions = string.Join(", ", _settings.MusicExtensions);
        VideoExtensions = string.Join(", ", _settings.VideoExtensions);
        MinimizeToTray = _settings.MinimizeToTray;
    }

    private void SaveSettings()
    {
        _settings.Set("VlcPath", VlcPath.Trim());
        _settings.Set("ScanIntervalMinutes", Math.Max(1, ScanInterval).ToString());
        _settings.Set("MusicExtensions", MusicExtensions.Replace(" ", ""));
        _settings.Set("VideoExtensions", VideoExtensions.Replace(" ", ""));
        _settings.Set("MinimizeToTray", MinimizeToTray.ToString().ToLower());
        StatusText = "Settings saved.";
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private string BuildReadyText() =>
        $"Ready — {_allMusic.Count:N0} music, {_allVideo.Count:N0} video files";

    private static bool ContainsCI(string? hay, string needle) =>
        hay != null && hay.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private static void Sync(ObservableCollection<MediaFile> col, List<MediaFile> source)
    {
        col.Clear();
        foreach (var item in source) col.Add(item);
    }

    private static void RunOnUi(Action action) =>
        WpfApplication.Current?.Dispatcher.Invoke(action);

    private static void RunOnUi(Func<Task> action) =>
        WpfApplication.Current?.Dispatcher.InvokeAsync(action);

    // ── INotifyPropertyChanged ────────────────────────────────────────────────

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(name);
    }

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
