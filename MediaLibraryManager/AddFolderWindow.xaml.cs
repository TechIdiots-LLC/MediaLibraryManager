using System.Windows;
using MediaLibraryManager.Models;

namespace MediaLibraryManager;

public partial class AddFolderWindow : Window
{
    public MediaType SelectedMediaType { get; private set; }
    public bool RecurseSubfolders { get; private set; }
    public string? FolderTag { get; private set; }

    /// <summary>Constructor for adding a new folder.</summary>
    public AddFolderWindow(string folderPath)
    {
        InitializeComponent();
        FolderPathText.Text = folderPath;
    }

    /// <summary>Constructor for editing an existing folder.
    /// Pre-populates all fields; folder path is read-only.</summary>
    public AddFolderWindow(MonitoredFolder existing)
    {
        InitializeComponent();
        Title = "Edit Monitored Folder";
        ConfirmButton.Content = "Save";

        FolderPathText.Text = existing.FolderPath;

        if (existing.MediaType == MediaType.Music)
            MusicRadio.IsChecked = true;
        else
            VideoRadio.IsChecked = true;

        RecurseCheck.IsChecked = existing.RecurseSubfolders;
        TagBox.Text = existing.Tag ?? string.Empty;
    }

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        SelectedMediaType = MusicRadio.IsChecked == true ? MediaType.Music : MediaType.Video;
        RecurseSubfolders = RecurseCheck.IsChecked == true;
        FolderTag = NormalizeTags(TagBox.Text);
        DialogResult = true;
    }

    /// <summary>
    /// Splits on commas, trims each part, deduplicates (case-insensitive),
    /// and rejoins with ", ".  Returns null when nothing remains.
    /// </summary>
    internal static string? NormalizeTags(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var parts = raw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
