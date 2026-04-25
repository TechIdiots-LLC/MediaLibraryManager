using System.Diagnostics;
using System.IO;
using System.Text;
using MediaLibraryManager.Models;

namespace MediaLibraryManager.Services;

/// <summary>
/// Generates M3U8 playlists from a set of MediaFile records and can open
/// them directly in VLC.  Supports linear and shuffled ordering.
/// </summary>
public class PlaylistService
{
    private readonly SettingsService _settings;

    public PlaylistService(SettingsService settings)
    {
        _settings = settings;
    }

    /// <summary>Generates an M3U8 string from the supplied files.</summary>
    public string GenerateM3U(IEnumerable<MediaFile> files, bool shuffle = false)
    {
        var list = files.ToList();
        if (shuffle)
            list = list.OrderBy(_ => Random.Shared.Next()).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("#EXTM3U");
        foreach (var file in list)
        {
            var duration = (int)file.DurationSeconds;
            var display = !string.IsNullOrWhiteSpace(file.Artist)
                ? $"{file.Artist} - {file.DisplayTitle}"
                : file.DisplayTitle;
            sb.AppendLine($"#EXTINF:{duration},{display}");
            sb.AppendLine(file.FilePath);
        }
        return sb.ToString();
    }

    /// <summary>Writes the playlist to a temp file and returns its path.</summary>
    public async Task<string> SavePlaylistAsync(IEnumerable<MediaFile> files, bool shuffle = false)
    {
        var content = GenerateM3U(files, shuffle);
        var tempDir = Path.Combine(Path.GetTempPath(), "MediaLibraryManager");
        Directory.CreateDirectory(tempDir);

        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var path = Path.Combine(tempDir, $"playlist_{stamp}.m3u");
        await File.WriteAllTextAsync(path, content, Encoding.UTF8);
        return path;
    }

    /// <summary>
    /// Saves the playlist and launches VLC with it.
    /// Throws <see cref="FileNotFoundException"/> when VLC cannot be located.
    /// </summary>
    public async Task OpenInVlcAsync(IEnumerable<MediaFile> files, bool shuffle = false)
    {
        var playlistPath = await SavePlaylistAsync(files, shuffle);
        var vlcPath = _settings.VlcPath;

        if (!File.Exists(vlcPath))
            throw new FileNotFoundException(
                $"VLC was not found at:\n{vlcPath}\n\nPlease update the VLC path in Settings.", vlcPath);

        Process.Start(new ProcessStartInfo
        {
            FileName = vlcPath,
            Arguments = $"\"{playlistPath}\"",
            UseShellExecute = false
        });
    }
}
