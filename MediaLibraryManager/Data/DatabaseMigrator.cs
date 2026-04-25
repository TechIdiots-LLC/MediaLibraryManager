using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace MediaLibraryManager.Data;

/// <summary>
/// Lightweight schema migrator for SQLite that runs before the app starts.
/// It checks each required column and adds it with ALTER TABLE if missing,
/// preserving all existing data.  This replaces the need for EF migrations
/// on a small app while ensuring forward compatibility across DB versions.
/// </summary>
public static class DatabaseMigrator
{
    private record ColumnDef(string Table, string Column, string SqlType, string? Default = null);

    /// <summary>
    /// All columns that must exist.  Add new entries here whenever the schema changes.
    /// The column will be silently skipped if it already exists.
    /// </summary>
    private static readonly ColumnDef[] RequiredColumns =
    [
        new("MonitoredFolders", "Tag",              "TEXT",    null),
        new("MediaFiles",       "Tag",              "TEXT",    null),
        new("MediaFiles",       "FileHash",         "TEXT",    null),
        new("MediaFiles",       "Title",            "TEXT",    null),
        new("MediaFiles",       "Artist",           "TEXT",    null),
        new("MediaFiles",       "Album",            "TEXT",    null),
        new("MediaFiles",       "DurationSeconds",  "REAL",    "0"),
        new("MediaFiles",       "MonitoredFolderId","INTEGER", null),
    ];

    public static void Migrate(string dbPath)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
        using var conn = new SqliteConnection(cs);
        conn.Open();

        foreach (var col in RequiredColumns)
            EnsureColumn(conn, col);
    }

    private static void EnsureColumn(SqliteConnection conn, ColumnDef col)
    {
        // PRAGMA table_info returns one row per existing column
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"PRAGMA table_info(\"{col.Table}\")";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                existing.Add(reader.GetString(1)); // column 1 = name
        }

        if (existing.Contains(col.Column)) return;

        // Table doesn't exist yet? EnsureCreated will handle it.
        if (existing.Count == 0) return;

        var defaultClause = col.Default != null ? $" DEFAULT {col.Default}" : "";
        using var alter = conn.CreateCommand();
        alter.CommandText =
            $"ALTER TABLE \"{col.Table}\" ADD COLUMN \"{col.Column}\" {col.SqlType}{defaultClause}";
        alter.ExecuteNonQuery();
    }
}
