namespace MediaLibraryManager.Models;

public class MonitoredFolder
{
    public int Id { get; set; }
    public string FolderPath { get; set; } = string.Empty;
    public MediaType MediaType { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool RecurseSubfolders { get; set; } = true;
    /// <summary>
    /// Free-form label applied to every file indexed from this folder
    /// (e.g. "Movies", "TV Shows", "Classical", "Jazz").
    /// </summary>
    public string? Tag { get; set; }
    public DateTime DateAdded { get; set; } = DateTime.UtcNow;

    public ICollection<MediaFile> MediaFiles { get; set; } = new List<MediaFile>();

    public string MediaTypeDisplay => MediaType == MediaType.Music ? "Music" : "Video";
}
