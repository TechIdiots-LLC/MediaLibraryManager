using System.IO;
using Microsoft.EntityFrameworkCore;
using MediaLibraryManager.Models;

namespace MediaLibraryManager.Data;

public class MediaLibraryContext : DbContext
{
    private static bool _walEnabled;
    private static readonly object _walLock = new();

    public DbSet<MediaFile> MediaFiles => Set<MediaFile>();
    public DbSet<MonitoredFolder> MonitoredFolders => Set<MonitoredFolder>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    protected override void OnConfiguring(DbContextOptionsBuilder options)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "MediaLibraryManager");
        Directory.CreateDirectory(dir);
        var dbPath = Path.Combine(dir, "library.db");
        options.UseSqlite($"Data Source={dbPath};Cache=Shared");

        // Enable WAL mode once per process so concurrent readers + a single
        // writer don't block each other during parallel indexing. Also set
        // synchronous=NORMAL for faster writes (still crash-safe in WAL).
        if (!_walEnabled)
        {
            lock (_walLock)
            {
                if (!_walEnabled)
                {
                    using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
                    cmd.ExecuteNonQuery();
                    _walEnabled = true;
                }
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MediaFile>()
            .HasIndex(f => f.FilePath)
            .IsUnique();

        modelBuilder.Entity<AppSetting>()
            .HasKey(s => s.Key);

        modelBuilder.Entity<MonitoredFolder>()
            .HasMany(f => f.MediaFiles)
            .WithOne(m => m.MonitoredFolder)
            .HasForeignKey(m => m.MonitoredFolderId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
