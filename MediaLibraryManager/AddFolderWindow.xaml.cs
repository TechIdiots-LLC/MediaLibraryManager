using System.Windows;
using MediaLibraryManager.Models;

namespace MediaLibraryManager;

public partial class AddFolderWindow : Window
{
    public MediaType SelectedMediaType { get; private set; }
    public bool RecurseSubfolders { get; private set; }
    public string? FolderTag { get; private set; }

    public AddFolderWindow(string folderPath)
    {
        InitializeComponent();
        FolderPathText.Text = folderPath;
    }

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        SelectedMediaType = MusicRadio.IsChecked == true ? MediaType.Music : MediaType.Video;
        RecurseSubfolders = RecurseCheck.IsChecked == true;
        FolderTag = string.IsNullOrWhiteSpace(TagBox.Text) ? null : TagBox.Text.Trim();
        DialogResult = true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
