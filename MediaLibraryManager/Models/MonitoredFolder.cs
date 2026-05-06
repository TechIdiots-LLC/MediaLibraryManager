namespace MediaLibraryManager.Models;

public class MonitoredFolder
{
    public int Id { get; set; }
    public string FolderPath { get; set; } = string.Empty;
    public MediaType MediaType { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool RecurseSubfolders { get; set; } = true;
    /// <summary>
    /// Comma-separated labels applied to every file indexed from this folder
    /// (e.g. "Movies, Action" or "Classical, Jazz").  Use <see cref="Tags"/>
    /// to get the individual values.
    /// </summary>
    public string? Tag { get; set; }

    /// <summary>Individual tags parsed from the comma-separated <see cref="Tag"/> string.</summary>
    public IReadOnlyList<string> Tags => ParseTags(Tag);

    internal static IReadOnlyList<string> ParseTags(string? raw) =>
        raw == null
            ? []
            : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                 .ToArray();

    public DateTime DateAdded { get; set; } = DateTime.UtcNow;

    public ICollection<MediaFile> MediaFiles { get; set; } = new List<MediaFile>();

    public string MediaTypeDisplay => MediaType == MediaType.Music ? "Music" : "Video";
}
