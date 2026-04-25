# Media Library Manager

A Windows desktop application for cataloguing and playing your local music and video collections. It monitors folders (including UNC network shares), indexes files into a searchable local database, and generates VLC playlists on demand — all from a clean WPF interface and a system-tray icon.

---

## Features

- **Folder monitoring** — Watch any number of local or UNC network share folders for music and video files. Supports recursive subfolder scanning.
- **Automatic indexing** — Files are scanned at a configurable interval. Metadata (title, artist, album, duration) is read via TagLib, and a partial MD5 hash of each file detects changes without hashing the entire file.
- **Tag / label system** — Assign a free-form label (e.g. *Movies*, *TV Shows*, *Classical*, *Podcasts*) to each monitored folder. All files in that folder inherit the label, and you can filter by it in the UI.
- **Live file watching** — A `FileSystemWatcher` per folder reacts to new, changed, and deleted files in real time, without waiting for the next scheduled scan.
- **VLC playlist generation** — Generate M3U8 playlists from any filtered view and open them directly in VLC, in linear or shuffled order. Playlists respect the current search text and tag filter.
- **System tray integration** — Minimize to tray to keep the app out of your taskbar. Right-click the tray icon for quick-launch submenus: *Music → [tag] → Play Linear / Shuffle* and *Video → [tag] → Play Linear / Shuffle*.
- **Single instance** — Launching a second copy brings the existing window to the foreground instead of opening a duplicate.
- **Window position memory** — The app saves and restores its window size and position between sessions, falling back to center-screen on first launch or if a saved monitor is no longer connected.
- **UNC share safety** — Offline network shares are never purged from the database; their files remain indexed until the share is reachable again.

---

## Screenshots

*(add screenshots here)*

---

## Requirements

| Requirement | Version |
|---|---|
| Windows | 10 / 11 |
| .NET | 8.0 (Windows) |
| VLC media player | Any recent version |

VLC is not bundled. The app auto-detects common install paths (`Program Files`, `Program Files (x86)`) and lets you browse for `vlc.exe` in Settings if needed.

---

## Getting Started

### Build from source

```
git clone https://github.com/<your-username>/MediaLibraryManager.git
cd MediaLibraryManager
dotnet build MediaLibraryManager.sln --configuration Release
```

Run the output from `MediaLibraryManager\bin\Release\net8.0-windows\MediaLibraryManager.exe`.

### First launch

1. Go to the **Folders** tab and click **Add Folder**.
2. Choose a folder, select *Music* or *Video*, optionally enter a tag/label, and click OK.
3. The app scans in the background — watch the status bar for progress.
4. Switch to the **Music** or **Video** tab, filter by tag or search text, and hit **Play All** or **Shuffle All**.

---

## Project Structure

```
MediaLibraryManager/
├── Models/
│   ├── MediaFile.cs          # Indexed file entity (path, hash, metadata, tag)
│   ├── MonitoredFolder.cs    # Watched folder config (path, type, tag, recurse)
│   └── AppSetting.cs         # Key-value persistent settings
├── Data/
│   ├── MediaLibraryContext.cs   # EF Core SQLite DbContext
│   └── DatabaseMigrator.cs      # Schema migration via PRAGMA / ALTER TABLE
├── Services/
│   ├── SettingsService.cs    # Read/write typed app settings
│   ├── LibraryService.cs     # CRUD operations for media files and folders
│   ├── IndexingService.cs    # Background scanner — TagLib metadata + partial MD5
│   ├── FileWatcherService.cs # Real-time FileSystemWatcher per folder
│   └── PlaylistService.cs    # M3U8 generation and VLC launch
├── ViewModels/
│   ├── MainViewModel.cs      # MVVM view model — collections, commands, filtering
│   └── RelayCommand.cs       # ICommand implementations (sync + async)
├── Converters/
│   └── ValueConverters.cs    # BoolToVisibility, NullToBool
├── MainWindow.xaml(.cs)      # Four-tab main window
├── AddFolderWindow.xaml(.cs) # Add-folder dialog
└── App.xaml(.cs)             # Startup, single-instance mutex, tray icon
```

---

## Configuration

All settings are stored in the SQLite database at `%AppData%\MediaLibraryManager\library.db` and are editable from the **Settings** tab.

| Setting | Default |
|---|---|
| Scan interval | 15 minutes |
| VLC path | Auto-detected |
| Music extensions | `.mp3 .flac .wav .m4a .ogg .wma .aac .opus .ape` |
| Video extensions | `.mp4 .mkv .avi .mov .wmv .m4v .flv .webm .ts .mpg .mpeg` |
| Minimize to tray | Off |

---

## Tech Stack

- **WPF + WinForms** (.NET 8, `net8.0-windows`) — WPF for the main UI; WinForms for `NotifyIcon` (tray) and `FolderBrowserDialog`
- **Entity Framework Core 8 + SQLite** — local database, schema-only (no EF Migrations)
- **TagLibSharp 2.3.0** — reads audio/video metadata tags
- **MVVM** — `INotifyPropertyChanged`, `RelayCommand`, `AsyncRelayCommand`

---

## License

BSD 3-Clause — see [LICENSE](LICENSE) for details.
