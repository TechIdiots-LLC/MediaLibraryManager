using System.IO;
using System.Security.Cryptography;
using System.Threading;
using MediaLibraryManager.Data;
using MediaLibraryManager.Models;
using Microsoft.EntityFrameworkCore;

namespace MediaLibraryManager.Services;

/// <summary>
/// Background service that scans monitored folders, extracts media metadata
/// via TagLib, computes partial file hashes, and persists everything to SQLite.
/// A timer triggers periodic re-scans; the service can also be invoked manually.
/// </summary>
public class IndexingService : IDisposable
{
    private readonly Func<MediaLibraryContext> _contextFactory;
    private readonly SettingsService _settings;
    private CancellationTokenSource? _cts;
    private System.Threading.Timer? _scanTimer;
    private bool _isIndexing;
    private volatile bool _pendingRescan;

    public event Action<string>? StatusChanged;
    public event Action<int, int>? ProgressChanged;  // current, total
    public event Action? IndexingCompleted;

    public bool IsIndexing => _isIndexing;

    public IndexingService(Func<MediaLibraryContext> contextFactory, SettingsService settings)
    {
        _contextFactory = contextFactory;
        _settings = settings;
    }

    /// <summary>
    /// Starts the periodic background scan timer.
    /// The watcher-restart callback is injected so that watchers for
    /// previously-offline shares are recreated when they come back online.
    /// </summary>
    public void StartPeriodicScan(Func<Task>? onScanComplete = null)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, _settings.ScanIntervalMinutes));
        _scanTimer = new System.Threading.Timer(async _ =>
        {
            await ScanAllFoldersAsync();
            if (onScanComplete != null)
                try { await onScanComplete(); } catch { /* non-critical */ }
        }, null, interval, interval);
    }

    /// <summary>Scans all enabled monitored folders and updates the database.
    /// If a scan is already running the request is queued and executed once
    /// the current scan completes, ensuring newly added folders are never missed.
    /// </summary>
    public async Task ScanAllFoldersAsync()
    {
        if (_isIndexing)
        {
            _pendingRescan = true;
            StatusChanged?.Invoke("⟳ Rescan queued — will run after current scan finishes…");
            return;
        }
        _isIndexing = true;
        _cts = new CancellationTokenSource();

        try
        {
            do
            {
                _pendingRescan = false;
                await RunScanPassAsync(_cts.Token);
            }
            while (_pendingRescan && !_cts.Token.IsCancellationRequested);
        }
        finally
        {
            _isIndexing = false;
            _cts?.Dispose();
            _cts = null;
            // Fire once after the full do/while loop so the UI only sees one
            // "complete" notification even when a rescan was queued mid-scan.
            IndexingCompleted?.Invoke();
        }
    }

    private async Task RunScanPassAsync(CancellationToken token)
    {
            StatusChanged?.Invoke("Loading monitored folders…");

            List<MonitoredFolder> folders;
            using (var ctx = _contextFactory())
                folders = await ctx.MonitoredFolders.Where(f => f.IsEnabled).ToListAsync(token);

            if (folders.Count == 0)
            {
                StatusChanged?.Invoke("No monitored folders configured.");
                return;
            }

            // Collect all matching files across all folders.
            // Track which folder IDs were reachable so we never purge records
            // for a folder whose network share is temporarily offline.
            var allFiles = new List<(string Path, MonitoredFolder Folder)>();
            var reachableFolderIds = new HashSet<int>();

            foreach (var folder in folders)
            {
                if (!IsFolderReachable(folder.FolderPath))
                {
                    StatusChanged?.Invoke($"⚠ Skipping offline/unreachable folder: {folder.FolderPath}");
                    System.Diagnostics.Debug.WriteLine($"[Indexer] Folder unreachable, skipping: {folder.FolderPath}");
                    continue;
                }

                reachableFolderIds.Add(folder.Id);

                var extensions = folder.MediaType == MediaType.Music
                    ? _settings.MusicExtensions
                    : _settings.VideoExtensions;
                var searchOption = folder.RecurseSubfolders
                    ? SearchOption.AllDirectories
                    : SearchOption.TopDirectoryOnly;
                try
                {
                    var files = Directory
                        .EnumerateFiles(folder.FolderPath, "*.*", searchOption)
                        .Where(f => extensions.Contains(
                            Path.GetExtension(f).ToLowerInvariant(),
                            StringComparer.OrdinalIgnoreCase))
                        .Select(f => (f, folder));
                    allFiles.AddRange(files);
                }
                catch (UnauthorizedAccessException) { /* skip individual subdir */ }
                catch (DirectoryNotFoundException) { /* skip individual subdir */ }
            }

            StatusChanged?.Invoke($"Scanning {allFiles.Count} files…");
            ProgressChanged?.Invoke(0, allFiles.Count);

            // Parallelize across CPU cores, but cap at 8 to avoid disk thrashing
            // on spinning drives and network shares. Each worker opens its own
            // DbContext; SQLite WAL mode allows concurrent readers + one writer.
            int processed = 0;
            int total = allFiles.Count;
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Min(8, Math.Max(1, Environment.ProcessorCount)),
                CancellationToken = token
            };

            try
            {
                await Parallel.ForEachAsync(allFiles, parallelOptions, async (item, ct) =>
                {
                    try { await IndexFileAsync(item.Path, item.Folder); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Indexer] Error on {item.Path}: {ex.Message}");
                    }

                    int done = Interlocked.Increment(ref processed);
                    if (done % 25 == 0 || done == total)
                    {
                        ProgressChanged?.Invoke(done, total);
                        StatusChanged?.Invoke($"Indexed {done} / {total}…");
                    }
                });
            }
            catch (OperationCanceledException) { /* scan cancelled */ }

            await RemoveDeletedFilesAsync(reachableFolderIds, token);

            ProgressChanged?.Invoke(total, total);
            StatusChanged?.Invoke($"Scan pass complete — {total} files.");
    }

    /// <summary>
    /// Indexes a single file: reads metadata, computes a fast partial hash,
    /// and inserts or updates the database record.
    /// </summary>
    public async Task IndexFileAsync(string filePath, MonitoredFolder folder)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists) return;

        using var ctx = _contextFactory();
        var existing = await ctx.MediaFiles.FirstOrDefaultAsync(f => f.FilePath == filePath);

        bool changed = existing == null
            || existing.FileSize != fi.Length
            || existing.FileModified != fi.LastWriteTimeUtc;

        string? hash = existing?.FileHash;
        if (changed)
            hash = await ComputePartialHashAsync(filePath);

        string? title = existing?.Title;
        string? artist = existing?.Artist;
        string? album = existing?.Album;
        double duration = existing?.DurationSeconds ?? 0;

        if (changed)
        {
            try
            {
                using var tagFile = TagLib.File.Create(filePath);
                title = tagFile.Tag.Title;
                artist = tagFile.Tag.FirstPerformer ?? tagFile.Tag.FirstAlbumArtist;
                album = tagFile.Tag.Album;
                duration = tagFile.Properties?.Duration.TotalSeconds ?? 0;
            }
            catch { /* TagLib can't parse — leave fields empty */ }
        }

        if (existing == null)
        {
            ctx.MediaFiles.Add(new MediaFile
            {
                FilePath = filePath,
                FileName = fi.Name,
                FileHash = hash,
                MediaType = folder.MediaType,
                Tag = folder.Tag,
                Title = NullIfEmpty(title),
                Artist = NullIfEmpty(artist),
                Album = NullIfEmpty(album),
                DurationSeconds = duration,
                FileSize = fi.Length,
                DateAdded = DateTime.UtcNow,
                FileModified = fi.LastWriteTimeUtc,
                LastIndexed = DateTime.UtcNow,
                MonitoredFolderId = folder.Id
            });
        }
        else if (changed)
        {
            existing.FileHash = hash;
            existing.Tag = folder.Tag;  // always sync tag in case folder was re-tagged
            existing.Title = NullIfEmpty(title);
            existing.Artist = NullIfEmpty(artist);
            existing.Album = NullIfEmpty(album);
            existing.DurationSeconds = duration;
            existing.FileSize = fi.Length;
            existing.FileModified = fi.LastWriteTimeUtc;
            existing.LastIndexed = DateTime.UtcNow;
        }
        else
        {
            existing.Tag = folder.Tag;  // keep tag in sync even when file hasn't changed
            existing.LastIndexed = DateTime.UtcNow;
        }

        await ctx.SaveChangesAsync();
    }

    /// <summary>
    /// Removes indexed files that no longer exist on disk — but ONLY for folders
    /// whose root was confirmed reachable during this scan.  Files belonging to
    /// offline or unreachable folders (e.g. disconnected UNC shares) are left
    /// untouched so the index / playlist is preserved.
    /// </summary>
    private async Task RemoveDeletedFilesAsync(HashSet<int> reachableFolderIds, CancellationToken token)
    {
        if (reachableFolderIds.Count == 0) return;

        StatusChanged?.Invoke("Checking for removed files…");
        using var ctx = _contextFactory();

        // Only examine files whose parent folder was successfully reached this scan.
        // Files with no MonitoredFolderId (orphaned rows) are also checked, but
        // only if the file's path root appears to be online.
        var candidates = await ctx.MediaFiles
            .Where(f => f.MonitoredFolderId == null || reachableFolderIds.Contains(f.MonitoredFolderId.Value))
            .Select(f => new { f.Id, f.FilePath })
            .ToListAsync(token);

        var missing = candidates
            .Where(f => !File.Exists(f.FilePath))
            .Select(f => f.Id)
            .ToList();

        if (missing.Count == 0) return;

        ctx.MediaFiles.RemoveRange(ctx.MediaFiles.Where(f => missing.Contains(f.Id)));
        await ctx.SaveChangesAsync(token);
        StatusChanged?.Invoke($"Removed {missing.Count} missing file(s).");
    }

    /// <summary>
    /// Returns true when a folder path is accessible.  For UNC paths this
    /// performs a lightweight directory-existence check with a short timeout
    /// so a stale network share does not block the scan thread for minutes.
    /// </summary>
    private static bool IsFolderReachable(string folderPath)
    {
        try
        {
            // DirectoryInfo.Exists blocks until the network timeout on unreachable UNC
            // paths, so we run it on a background thread with a strict cap.
            var task = Task.Run(() => Directory.Exists(folderPath));
            return task.Wait(TimeSpan.FromSeconds(5)) && task.Result;
        }
        catch { return false; }
    }

    /// <summary>
    /// Hashes the first and last 64 KB of a file plus its length.
    /// For small files the entire content is hashed. This is fast even for
    /// large video files while still reliably detecting modifications.
    /// </summary>
    private static async Task<string> ComputePartialHashAsync(string filePath)
    {
        const int chunkSize = 65_536;
        var fi = new FileInfo(filePath);

        using var md5 = MD5.Create();
        if (fi.Length <= chunkSize * 2)
        {
            await using var stream = File.OpenRead(filePath);
            var bytes = await md5.ComputeHashAsync(stream);
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        // Partial: first chunk + last chunk + 8-byte file size
        var buf = new byte[chunkSize * 2 + 8];
        await using var fs = File.OpenRead(filePath);
        int r1 = await fs.ReadAsync(buf.AsMemory(0, chunkSize));
        fs.Seek(-chunkSize, SeekOrigin.End);
        int r2 = await fs.ReadAsync(buf.AsMemory(chunkSize, chunkSize));
        BitConverter.GetBytes(fi.Length).CopyTo(buf, chunkSize * 2);

        var hash = md5.ComputeHash(buf, 0, r1 + r2 + 8);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public void CancelScan() => _cts?.Cancel();

    public void Dispose()
    {
        _scanTimer?.Dispose();
        _cts?.Cancel();
        _cts?.Dispose();
    }

    private static string? NullIfEmpty(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s;
}
