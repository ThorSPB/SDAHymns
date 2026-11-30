using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace SDAHymns.Core.Data;

/// <summary>
/// The database the app runs on lives in the user's data folder, not next to the app: an update
/// replaces the app folder, and with it everything the user had set (docs/DECISIONS.md D11).
/// </summary>
/// <remarks>
/// The shipped <c>Resources/hymns.db</c> is the source of the hymns. On first start it is copied to
/// the data folder. On later starts the user's copy gets the new migrations (schema and built-in
/// profiles) and, when the shipped file changed, the shipped hymns: books, titles and verses are
/// replaced, matched by book and number, while favourites, history, settings, profiles and queues
/// stay. The copy is backed up before it is touched.
/// </remarks>
public static class UserDatabase
{
    public const string FileName = "hymns.db";

    private const string StampKey = "ShippedContentStamp";

    /// <summary>Where the user's data lives: %AppData%\SDAHymns on Windows, the local data folder elsewhere.</summary>
    public static string DefaultDirectory()
    {
        var overridden = Environment.GetEnvironmentVariable("SDAHYMNS_DATA");
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return overridden;
        }

        var root = Environment.GetFolderPath(OperatingSystem.IsWindows()
            ? Environment.SpecialFolder.ApplicationData
            : Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "SDAHymns");
    }

    /// <summary>Makes the user's database current and returns its path.</summary>
    public static string Prepare(string shippedPath, string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        var userPath = Path.Combine(dataDirectory, FileName);
        var stamp = Stamp(shippedPath);

        if (!File.Exists(userPath))
        {
            File.Copy(shippedPath, userPath);
            WriteStamp(userPath, stamp);
            return userPath;
        }

        Backup(userPath, userPath + ".bak");

        using (var context = Open(userPath))
        {
            context.Database.Migrate();
        }

        if (ReadStamp(userPath) != stamp)
        {
            RefreshHymns(userPath, shippedPath);
            WriteStamp(userPath, stamp);
        }

        return userPath;
    }

    private static HymnsContext Open(string path) =>
        new(new DbContextOptionsBuilder<HymnsContext>().UseSqlite($"Data Source={path};Pooling=False").Options);

    private static SqliteConnection Connect(string path)
    {
        var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        return connection;
    }

    /// <summary>The shipped file's fingerprint: any change to it means new hymns may be in it.</summary>
    private static string Stamp(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string? ReadStamp(string userPath)
    {
        using var connection = Connect(userPath);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM AppSettingsKeyValue WHERE Key = $key";
        command.Parameters.AddWithValue("$key", StampKey);
        return command.ExecuteScalar() as string;
    }

    private static void WriteStamp(string userPath, string stamp)
    {
        using var connection = Connect(userPath);
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM AppSettingsKeyValue WHERE Key = $key;
            INSERT INTO AppSettingsKeyValue (Key, Value, Description, CreatedAt, UpdatedAt)
            VALUES ($key, $value, 'Fingerprint of the shipped hymns.db last merged in', $now, $now);
            """;
        command.Parameters.AddWithValue("$key", StampKey);
        command.Parameters.AddWithValue("$value", stamp);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    private static void Backup(string from, string to)
    {
        using var source = Connect(from);
        using var target = Connect(to);
        source.BackupDatabase(target);
    }

    /// <summary>
    /// Brings in the shipped books, hymns and verses. Hymns are matched by book and number, so the
    /// user's hymn rows - and what points at them: queues, recordings, statistics - keep their ids.
    /// Columns are read from the schema, so a column added later travels without a change here.
    /// </summary>
    private static void RefreshHymns(string userPath, string shippedPath)
    {
        using var connection = Connect(userPath);
        Execute(connection, null, "ATTACH DATABASE $shipped AS shipped", ("$shipped", shippedPath));
        using var transaction = connection.BeginTransaction();

        // Books, by slug.
        var bookColumns = Columns(connection, transaction, "HymnCategories", except: ["Id"]);
        Execute(connection, transaction, $"""
            INSERT INTO HymnCategories ({List(bookColumns)})
            SELECT {List(bookColumns, "s.")} FROM shipped.HymnCategories s
            WHERE NOT EXISTS (SELECT 1 FROM HymnCategories c WHERE c.Slug = s.Slug)
            """);
        Execute(connection, transaction, $"""
            UPDATE HymnCategories SET {string.Join(", ", bookColumns.Where(c => c != "Slug").Select(c =>
                $"\"{c}\" = (SELECT s.\"{c}\" FROM shipped.HymnCategories s WHERE s.Slug = HymnCategories.Slug)"))}
            WHERE Slug IN (SELECT Slug FROM shipped.HymnCategories)
            """);

        // Hymns, by book and number. The user's own columns (favourite, history) are never copied.
        Execute(connection, transaction, """
            CREATE TEMP TABLE ShippedHymn AS
            SELECT s.Id AS ShippedId, c.Id AS CategoryId, s.Number AS Number
            FROM shipped.Hymns s
            JOIN shipped.HymnCategories sc ON sc.Id = s.CategoryId
            JOIN HymnCategories c ON c.Slug = sc.Slug
            """);
        var hymnColumns = Columns(connection, transaction, "Hymns", except: ["Id", "CategoryId", "Number", "AccessCount", "IsFavorite", "LastAccessedAt"]);
        Execute(connection, transaction, $"""
            INSERT INTO Hymns (CategoryId, Number, AccessCount, IsFavorite, {List(hymnColumns)})
            SELECT m.CategoryId, m.Number, 0, 0, {List(hymnColumns, "s.")}
            FROM ShippedHymn m JOIN shipped.Hymns s ON s.Id = m.ShippedId
            WHERE NOT EXISTS (SELECT 1 FROM Hymns h WHERE h.CategoryId = m.CategoryId AND h.Number = m.Number)
            """);
        Execute(connection, transaction, $"""
            UPDATE Hymns SET {string.Join(", ", hymnColumns.Select(c =>
                $"\"{c}\" = (SELECT s.\"{c}\" FROM ShippedHymn m JOIN shipped.Hymns s ON s.Id = m.ShippedId WHERE m.CategoryId = Hymns.CategoryId AND m.Number = Hymns.Number)"))}
            WHERE EXISTS (SELECT 1 FROM ShippedHymn m WHERE m.CategoryId = Hymns.CategoryId AND m.Number = Hymns.Number)
            """);

        // Verses: the shipped ones, wholesale, for every shipped hymn.
        var verseColumns = Columns(connection, transaction, "Verses", except: ["Id", "HymnId"]);
        Execute(connection, transaction, """
            DELETE FROM Verses WHERE HymnId IN (
                SELECT h.Id FROM Hymns h JOIN ShippedHymn m ON m.CategoryId = h.CategoryId AND m.Number = h.Number)
            """);
        Execute(connection, transaction, $"""
            INSERT INTO Verses (HymnId, {List(verseColumns)})
            SELECT h.Id, {List(verseColumns, "v.")}
            FROM shipped.Verses v
            JOIN ShippedHymn m ON m.ShippedId = v.HymnId
            JOIN Hymns h ON h.CategoryId = m.CategoryId AND h.Number = m.Number
            """);

        Execute(connection, transaction, "DROP TABLE ShippedHymn");
        transaction.Commit();
        Execute(connection, null, "DETACH DATABASE shipped");
    }

    private static List<string> Columns(SqliteConnection connection, SqliteTransaction transaction, string table, string[] except)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
        var columns = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var name = reader.GetString(0);
            if (!except.Contains(name))
            {
                columns.Add(name);
            }
        }

        return columns;
    }

    private static string List(IEnumerable<string> columns, string prefix = "") =>
        string.Join(", ", columns.Select(c => $"{prefix}\"{c}\""));

    private static void Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }
}
