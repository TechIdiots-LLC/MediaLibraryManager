using System.IO;
using MediaLibraryManager.Data;
using MediaLibraryManager.Models;
using Microsoft.EntityFrameworkCore;

namespace MediaLibraryManager.Services;

/// <summary>
/// Creates and manages FileSystemWatcher instances for each monitored folder.
/// Real-time file events are forwarded to the IndexingService.
/// </summary>
public class FileWatcherService : IDisposable
{
    private readonly Func<MediaLibraryContext> _contextFactory;
    private readonly IndexingService _indexingService;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public FileWatcherService(Func<MediaLibraryContext> contextFactory, IndexingService indexingService)
    {
        _contextFactory = contextFactory;
        _indexingService = indexingService;
    }

    /// <summary>Restarts all watchers based on the current set of monitored folders.</summary>
    public async Task StartAsync()
    {
        DisposeWatchers();

        List<MonitoredFolder> folders;
        using var ctx = _contextFactory();
        folders = await ctx.MonitoredFolders.Where(f => f.IsEnabled).ToListAsync();

        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder.FolderPath)) continue;
            AddWatcher(folder);
        }
    }

    private void AddWatcher(MonitoredFolder folder)
    {
        var watcher = new FileSystemWatcher(folder.FolderPath)
        {
            IncludeSubdirectories = folder.RecurseSubfolders,
            EnableRaisingEvents = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
        };

        var folderCopy = folder;
        watcher.Created += (_, e) => OnFileEventThrottled(e.FullPath, folderCopy);
        watcher.Changed += (_, e) => OnFileEventThrottled(e.FullPath, folderCopy);
        watcher.Deleted += (_, e) => OnFileDeleted(e.FullPath);
        watcher.Renamed += (_, e) =>
        {
            OnFileDeleted(e.OldFullPath);
            OnFileEventThrottled(e.FullPath, folderCopy);
        };
        watcher.Error += (_, e) =>
        {
            var ex = e.GetException();
            System.Diagnostics.Debug.WriteLine($"[Watcher] Error on '{folder.FolderPath}': {ex.Message}");
            // DisableRaisingEvents to prevent the watcher from entering a tight
            // error loop when a network share disconnects.  The next periodic
            // scan will call StartAsync() which recreates watchers for any
            // folders that have come back online.
            try { watcher.EnableRaisingEvents = false; } catch { /* already disposed */ }
        };

        _watchers.Add(watcher);
    }

    // Debounce rapid events (e.g. applications writing in multiple flushes)
    private void OnFileEventThrottled(string filePath, MonitoredFolder folder)
    {
        Task.Run(async () =>
        {
            await Task.Delay(700);
            if (!await _writeLock.WaitAsync(0)) return;
            try { await _indexingService.IndexFileAsync(filePath, folder); }
            catch { /* swallow — errors logged inside IndexFileAsync */ }
            finally { _writeLock.Release(); }
        });
    }

    private void OnFileDeleted(string filePath)
    {
        Task.Run(async () =>
        {
            await _writeLock.WaitAsync();
            try
            {
                using var ctx = _contextFactory();
                var file = ctx.MediaFiles.FirstOrDefault(f => f.FilePath == filePath);
                if (file != null)
                {
                    ctx.MediaFiles.Remove(file);
                    await ctx.SaveChangesAsync();
                }
            }
            finally { _writeLock.Release(); }
        });
    }

    private void DisposeWatchers()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
    }

    public void Dispose()
    {
        DisposeWatchers();
        _writeLock.Dispose();
    }
}
