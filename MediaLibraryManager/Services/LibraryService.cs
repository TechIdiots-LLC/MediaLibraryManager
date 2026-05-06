using Microsoft.EntityFrameworkCore;
using MediaLibraryManager.Data;
using MediaLibraryManager.Models;

namespace MediaLibraryManager.Services;

/// <summary>
/// CRUD operations for the media library database.
/// </summary>
public class LibraryService
{
    private readonly Func<MediaLibraryContext> _contextFactory;

    public LibraryService(Func<MediaLibraryContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<List<MediaFile>> GetMusicFilesAsync()
    {
        using var ctx = _contextFactory();
        return await ctx.MediaFiles
            .Where(f => f.MediaType == MediaType.Music)
            .OrderBy(f => f.Artist)
            .ThenBy(f => f.Album)
            .ThenBy(f => f.Title ?? f.FileName)
            .ToListAsync();
    }

    public async Task<List<MediaFile>> GetVideoFilesAsync()
    {
        using var ctx = _contextFactory();
        return await ctx.MediaFiles
            .Where(f => f.MediaType == MediaType.Video)
            .OrderBy(f => f.Title ?? f.FileName)
            .ToListAsync();
    }

    public async Task<List<MonitoredFolder>> GetMonitoredFoldersAsync()
    {
        using var ctx = _contextFactory();
        return await ctx.MonitoredFolders
            .OrderBy(f => f.FolderPath)
            .ToListAsync();
    }

    public async Task AddMonitoredFolderAsync(
        string path, MediaType mediaType, bool recurse, string? tag = null)
    {
        using var ctx = _contextFactory();
        if (await ctx.MonitoredFolders.AnyAsync(f => f.FolderPath == path))
            return;
        ctx.MonitoredFolders.Add(new MonitoredFolder
        {
            FolderPath = path,
            MediaType = mediaType,
            RecurseSubfolders = recurse,
            Tag = NormalizeTags(tag),
            IsEnabled = true,
            DateAdded = DateTime.UtcNow
        });
        await ctx.SaveChangesAsync();
    }

    public async Task UpdateMonitoredFolderAsync(
        int id, MediaType mediaType, bool recurse, string? tag)
    {
        using var ctx = _contextFactory();
        var folder = await ctx.MonitoredFolders.FindAsync(id);
        if (folder == null) return;

        var normalizedTag = NormalizeTags(tag);
        folder.MediaType = mediaType;
        folder.RecurseSubfolders = recurse;
        folder.Tag = normalizedTag;

        // Keep indexed files in sync with the new metadata
        await ctx.MediaFiles
            .Where(f => f.MonitoredFolderId == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(f => f.MediaType, mediaType)
                .SetProperty(f => f.Tag, normalizedTag));

        await ctx.SaveChangesAsync();
    }

    public async Task RemoveMonitoredFolderAsync(int id)
    {
        using var ctx = _contextFactory();
        var folder = await ctx.MonitoredFolders.FindAsync(id);
        if (folder == null) return;

        // Also remove associated indexed files
        var files = ctx.MediaFiles.Where(f => f.MonitoredFolderId == id);
        ctx.MediaFiles.RemoveRange(files);
        ctx.MonitoredFolders.Remove(folder);
        await ctx.SaveChangesAsync();
    }

    public async Task<(int music, int video)> GetCountsAsync()
    {
        using var ctx = _contextFactory();
        var music = await ctx.MediaFiles.CountAsync(f => f.MediaType == MediaType.Music);
        var video = await ctx.MediaFiles.CountAsync(f => f.MediaType == MediaType.Video);
        return (music, video);
    }

    /// <summary>
    /// Splits on commas, trims each part, deduplicates (case-insensitive),
    /// and rejoins with ", ".  Returns null when nothing meaningful remains.
    /// </summary>
    private static string? NormalizeTags(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var parts = raw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }
}
