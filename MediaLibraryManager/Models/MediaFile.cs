using System.IO;

namespace MediaLibraryManager.Models;

public enum MediaType { Music = 0, Video = 1 }

public class MediaFile
{
    public int Id { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string? FileHash { get; set; }
    public MediaType MediaType { get; set; }

    // Tag metadata
    public string? Title { get; set; }
    public string? Artist { get; set; }
    public string? Album { get; set; }
    public double DurationSeconds { get; set; }

    /// <summary>Comma-separated labels inherited from the MonitoredFolder at index time.
    /// Use <see cref="Tags"/> to get the individual values.</summary>
    public string? Tag { get; set; }

    /// <summary>Individual tags parsed from the comma-separated <see cref="Tag"/> string.</summary>
    public IReadOnlyList<string> Tags => MonitoredFolder.ParseTags(Tag);

    public long FileSize { get; set; }
    public DateTime DateAdded { get; set; } = DateTime.UtcNow;
    public DateTime FileModified { get; set; }
    public DateTime LastIndexed { get; set; } = DateTime.UtcNow;

    public int? MonitoredFolderId { get; set; }
    public MonitoredFolder? MonitoredFolder { get; set; }

    // Display helpers (not mapped to DB)
    public string DisplayTitle => !string.IsNullOrWhiteSpace(Title) ? Title : Path.GetFileNameWithoutExtension(FileName);

    public string DurationDisplay => DurationSeconds > 0
        ? TimeSpan.FromSeconds(DurationSeconds).ToString(DurationSeconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss")
        : string.Empty;

    public string FileSizeDisplay => FileSize switch
    {
        >= 1_073_741_824 => $"{FileSize / 1_073_741_824.0:F1} GB",
        >= 1_048_576     => $"{FileSize / 1_048_576.0:F1} MB",
        >= 1_024         => $"{FileSize / 1_024.0:F0} KB",
        _                => $"{FileSize} B"
    };
}
