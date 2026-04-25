using System.IO;
using MediaLibraryManager.Data;
using MediaLibraryManager.Models;

namespace MediaLibraryManager.Services;

/// <summary>
/// Reads and writes persistent application settings stored in the SQLite database.
/// </summary>
public class SettingsService
{
    private readonly Func<MediaLibraryContext> _contextFactory;

    public static readonly string[] DefaultMusicExtensions =
        { ".mp3", ".flac", ".wav", ".m4a", ".ogg", ".wma", ".aac", ".opus", ".ape" };

    public static readonly string[] DefaultVideoExtensions =
        { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".m4v", ".flv", ".webm", ".ts", ".mpg", ".mpeg" };

    public SettingsService(Func<MediaLibraryContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public string Get(string key, string defaultValue = "")
    {
        using var ctx = _contextFactory();
        return ctx.AppSettings.Find(key)?.Value ?? defaultValue;
    }

    public void Set(string key, string value)
    {
        using var ctx = _contextFactory();
        var setting = ctx.AppSettings.Find(key);
        if (setting == null)
            ctx.AppSettings.Add(new AppSetting { Key = key, Value = value });
        else
            setting.Value = value;
        ctx.SaveChanges();
    }

    public int ScanIntervalMinutes
    {
        get => int.TryParse(Get("ScanIntervalMinutes", "15"), out var v) ? v : 15;
        set => Set("ScanIntervalMinutes", value.ToString());
    }

    public string VlcPath
    {
        get => Get("VlcPath", DetectVlcPath());
        set => Set("VlcPath", value);
    }

    public string[] MusicExtensions
        => Get("MusicExtensions", string.Join(",", DefaultMusicExtensions))
           .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public string[] VideoExtensions
        => Get("VideoExtensions", string.Join(",", DefaultVideoExtensions))
           .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool MinimizeToTray
        => bool.TryParse(Get("MinimizeToTray", "true"), out var v) ? v : true;

    private static string DetectVlcPath()
    {
        string[] candidates = {
            @"C:\Program Files\VideoLAN\VLC\vlc.exe",
            @"C:\Program Files (x86)\VideoLAN\VLC\vlc.exe",
        };
        return candidates.FirstOrDefault(File.Exists) ?? @"C:\Program Files\VideoLAN\VLC\vlc.exe";
    }
}
