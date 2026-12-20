using System.Globalization;
using Microsoft.Data.Sqlite;
using WhisperFlow.Core.Logging;

namespace WhisperFlow.Core.Data;

/// <summary>Die Datenbank wurde von einer neueren WhisperFlow-Version angelegt.</summary>
public sealed class DatabaseTooNewException(int fileVersion, int supportedVersion)
    : Exception($"Die Datenbank hat Schema-Version {fileVersion}, diese WhisperFlow-Version unterstützt höchstens {supportedVersion}. Bitte die neuere Version verwenden.")
{
    public int FileVersion { get; } = fileVersion;
    public int SupportedVersion { get; } = supportedVersion;
}

public sealed class DatabaseMigrationException(int targetVersion, string name, Exception inner)
    : Exception($"Datenbank-Migration auf Version {targetVersion} ({name}) fehlgeschlagen. Die Datenbank wurde nicht verändert.", inner)
{
    public int TargetVersion { get; } = targetVersion;
}

/// <summary>
/// Lokale SQLite-Datenbank von WhisperFlow. Öffnet Verbindungen mit Fremdschlüsselprüfung und WAL
/// und bringt das Schema per <see cref="Migrate"/> auf den neuesten Stand.
/// </summary>
public sealed class AppDatabase
{
    private const string Category = "Database";
    private readonly ILogger _log;
    private readonly IReadOnlyList<Migration> _migrations;
    private readonly string? _backupDirectory;

    public AppDatabase(string filePath, ILogger? logger = null, string? backupDirectory = null)
        : this(filePath, Migrations.All, logger, backupDirectory)
    {
    }

    internal AppDatabase(string filePath, IReadOnlyList<Migration> migrations, ILogger? logger = null, string? backupDirectory = null)
    {
        FilePath = Path.GetFullPath(filePath);
        _migrations = migrations.OrderBy(m => m.Version).ToList();
        _log = logger ?? NullLogger.Instance;
        _backupDirectory = backupDirectory;

        for (var i = 0; i < _migrations.Count; i++)
        {
            if (_migrations[i].Version != i + 1)
            {
                throw new InvalidOperationException("Migrationen müssen lückenlos bei Version 1 beginnen.");
            }
        }

        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 10
        }.ToString();
    }

    public string FilePath { get; }
    public string ConnectionString { get; }
    public int LatestVersion => _migrations.Count == 0 ? 0 : _migrations[^1].Version;

    public SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA busy_timeout = 5000;";
        cmd.ExecuteNonQuery();
        return connection;
    }

    public int GetSchemaVersion()
    {
        using var connection = OpenConnection();
        return GetUserVersion(connection);
    }

    /// <summary>
    /// Führt fehlende Migrationen aus. Jede Migration läuft in einer eigenen Transaktion; schlägt sie fehl,
    /// bleibt die Datenbank auf dem vorherigen Stand. Vor dem Umbau einer bestehenden Datenbank wird eine Sicherung angelegt.
    /// </summary>
    /// <returns>Die Schemaversion nach der Migration.</returns>
    public int Migrate()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        using var connection = OpenConnection();
        var current = GetUserVersion(connection);

        if (current > LatestVersion)
        {
            throw new DatabaseTooNewException(current, LatestVersion);
        }

        if (current == LatestVersion)
        {
            _log.Info(Category, $"Schema aktuell (Version {current}).");
            return current;
        }

        if (current > 0)
        {
            BackupBeforeMigration(connection, current);
        }

        foreach (var migration in _migrations.Where(m => m.Version > current))
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText = migration.Sql;
                    cmd.ExecuteNonQuery();
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText = $"PRAGMA user_version = {migration.Version.ToString(CultureInfo.InvariantCulture)};";
                    cmd.ExecuteNonQuery();
                }

                transaction.Commit();
                _log.Info(Category, $"Migration auf Version {migration.Version} ausgeführt: {migration.Name}.");
            }
            catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
            {
                transaction.Rollback();
                _log.Error(Category, $"Migration auf Version {migration.Version} fehlgeschlagen.", ex);
                throw new DatabaseMigrationException(migration.Version, migration.Name, ex);
            }
        }

        return GetUserVersion(connection);
    }

    /// <summary>Prüft die Datei mit <c>PRAGMA integrity_check</c>.</summary>
    public bool CheckIntegrity()
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check;";
        return string.Equals(cmd.ExecuteScalar() as string, "ok", StringComparison.OrdinalIgnoreCase);
    }

    private static int GetUserVersion(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private void BackupBeforeMigration(SqliteConnection connection, int fromVersion)
    {
        var directory = _backupDirectory ?? Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(directory);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var target = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(FilePath)}.v{fromVersion}-{stamp}.db");

        // SQLite-Online-Backup: konsistente Kopie auch im WAL-Modus.
        using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = target, Pooling = false }.ToString());
        destination.Open();
        connection.BackupDatabase(destination);
        _log.Info(Category, $"Sicherung vor Migration angelegt: {Path.GetFileName(target)}.");
    }
}
