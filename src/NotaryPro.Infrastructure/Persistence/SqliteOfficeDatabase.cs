using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Serializes access to the single-user local database. The passphrase is held
/// only in process memory and is never written to settings or a connection file.
/// </summary>
public sealed class SqliteOfficeDatabase : IDisposable
{
    internal const int CurrentSchemaVersion = 2;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _passphrase;
    private bool _initialized;
    private bool _disposed;

    public SqliteOfficeDatabase(string databasePath, string passphrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);

        DatabasePath = Path.GetFullPath(databasePath);
        _passphrase = passphrase;
    }

    public string DatabasePath { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
                return;

            var passphrase = _passphrase
                ?? throw new ObjectDisposedException(nameof(SqliteOfficeDatabase));

            var directory = Path.GetDirectoryName(DatabasePath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var wasNewDatabase = !File.Exists(DatabasePath);
            try
            {
                using var connection = wasNewDatabase
                    ? SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(DatabasePath, passphrase)
                    : SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(DatabasePath, passphrase);

                var options = new DbContextOptionsBuilder<OfficeDbContext>()
                    .UseSqlite(connection)
                    .Options;

                await using var context = new OfficeDbContext(options);
                var schemaVersion = ReadSchemaVersion(connection);

                if (schemaVersion < 0 || schemaVersion > CurrentSchemaVersion)
                {
                    throw new InvalidOperationException(
                        $"The database schema version ({schemaVersion}) is not supported by this application (supported: 1..{CurrentSchemaVersion}).");
                }

                var effectiveSchemaVersion = schemaVersion;
                if (schemaVersion == 0)
                {
                    // Version 0 is reserved for a newly created database (or an
                    // interrupted first initialization). EnsureCreated is only
                    // used for this baseline; it is not a schema upgrade tool.
                    await context.Database.EnsureCreatedAsync(cancellationToken);
                    await context.Database.ExecuteSqlRawAsync(
                        "PRAGMA user_version = 1;",
                        cancellationToken);
                    effectiveSchemaVersion = 1;
                }

                SqliteSchemaMigrator.ApplyPending(connection, effectiveSchemaVersion, cancellationToken);
                _initialized = true;
            }
            catch
            {
                if (wasNewDatabase)
                    DeleteDatabaseAndSidecars(DatabasePath);
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    internal async Task<T> WithContextAsync<T>(
        Func<OfficeDbContext, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_initialized)
                throw new InvalidOperationException("The encrypted local database has not been initialized.");

            var passphrase = _passphrase
                ?? throw new ObjectDisposedException(nameof(SqliteOfficeDatabase));

            using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(DatabasePath, passphrase);
            var options = new DbContextOptionsBuilder<OfficeDbContext>()
                .UseSqlite(connection)
                .Options;

            await using var context = new OfficeDbContext(options);
            return await operation(context, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal Task WithContextAsync(
        Func<OfficeDbContext, CancellationToken, Task> operation,
        CancellationToken cancellationToken) =>
        WithContextAsync(
            async (context, token) =>
            {
                await operation(context, token);
                return true;
            },
            cancellationToken);

    private static int ReadSchemaVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void DeleteDatabaseAndSidecars(string databasePath)
    {
        foreach (var path in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    /// <summary>
    /// Creates a new encrypted snapshot using SQLite Online Backup API.
    /// The cancellation token controls waiting for the database gate; the native
    /// BackupDatabase operation itself is not interruptible.
    /// </summary>
    public async Task<EncryptedDatabaseBackupInfo> CreateEncryptedBackupAsync(
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullBackupPath = Path.GetFullPath(backupPath);
        if (string.Equals(fullBackupPath, DatabasePath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A backup must not overwrite the live database.", nameof(backupPath));

        var directory = Path.GetDirectoryName(fullBackupPath)
            ?? throw new ArgumentException("The backup path must include a directory.", nameof(backupPath));
        Directory.CreateDirectory(directory);

        await _gate.WaitAsync(cancellationToken);
        string? temporaryPath = null;
        try
        {
            if (!_initialized)
                throw new InvalidOperationException("The encrypted local database has not been initialized.");
            if (File.Exists(fullBackupPath))
                throw new IOException("Refusing to overwrite an existing backup.");

            var passphrase = _passphrase
                ?? throw new ObjectDisposedException(nameof(SqliteOfficeDatabase));

            temporaryPath = Path.Combine(
                directory,
                $".{Path.GetFileName(fullBackupPath)}.{Guid.NewGuid():N}.partial");

            cancellationToken.ThrowIfCancellationRequested();

            await Task.Run(() =>
            {
                using var source = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(
                    DatabasePath, passphrase);
                using var destination = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(
                    temporaryPath, passphrase);

                SetJournalMode(destination, "DELETE");
                source.BackupDatabase(destination);

                // Keep the archived snapshot independent of WAL sidecars.
                SetJournalMode(destination, "DELETE");
                VerifyBackupConnection(destination);
            }, CancellationToken.None).ConfigureAwait(false);

            CleanupSidecars(temporaryPath);

            var fileInfo = new FileInfo(temporaryPath);
            if (!fileInfo.Exists || fileInfo.Length == 0)
                throw new InvalidDataException("The encrypted backup file is missing or empty.");

            string sha256;
            await using (var stream = File.OpenRead(temporaryPath))
            {
                var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
                sha256 = Convert.ToHexString(hash);
            }

            // Same-directory rename prevents readers from observing a partial backup.
            File.Move(temporaryPath, fullBackupPath);
            temporaryPath = null;

            var finalInfo = new FileInfo(fullBackupPath);
            return new EncryptedDatabaseBackupInfo(
                fullBackupPath,
                finalInfo.Length,
                sha256,
                DateTimeOffset.UtcNow);
        }
        finally
        {
            if (temporaryPath is not null)
            {
                CleanupSidecars(temporaryPath);
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }

            _gate.Release();
        }
    }

    private static void SetJournalMode(SqliteConnection connection, string expectedMode)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA journal_mode = {expectedMode};";
        var actual = Convert.ToString(
            command.ExecuteScalar(),
            System.Globalization.CultureInfo.InvariantCulture);

        if (!string.Equals(actual, expectedMode, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The backup database journal mode is '{actual}', not '{expectedMode}'.");
    }

    private static void VerifyBackupConnection(SqliteConnection connection)
    {
        using (var cipherCommand = connection.CreateCommand())
        {
            cipherCommand.CommandText = "PRAGMA cipher;";
            var cipher = Convert.ToString(
                cipherCommand.ExecuteScalar(),
                System.Globalization.CultureInfo.InvariantCulture);

            if (!string.Equals(cipher, "sqlcipher", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The backup destination is not using the required SQLCipher-compatible cipher.");
        }

        using (var legacyCommand = connection.CreateCommand())
        {
            legacyCommand.CommandText = "PRAGMA legacy;";
            var legacy = Convert.ToString(
                legacyCommand.ExecuteScalar(),
                System.Globalization.CultureInfo.InvariantCulture);

            if (!string.Equals(legacy, "4", StringComparison.Ordinal))
                throw new InvalidDataException("The backup destination is not using SQLCipher compatibility level 4.");
        }

        using var integrityCommand = connection.CreateCommand();
        integrityCommand.CommandText = "PRAGMA integrity_check;";
        using var reader = integrityCommand.ExecuteReader();

        var rows = 0;
        while (reader.Read())
        {
            rows++;
            var result = reader.GetString(0);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The encrypted backup failed SQLite integrity_check: {result}");
        }

        if (rows != 1)
            throw new InvalidDataException("The encrypted backup returned an unexpected integrity_check result.");
    }

    private static void CleanupSidecars(string databasePath)
    {
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            var sidecar = databasePath + suffix;
            if (File.Exists(sidecar))
                File.Delete(sidecar);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _passphrase = null;
        _disposed = true;
    }
}

/// <summary>
/// Applies small, ordered SQLite schema upgrades. Each migration and its
/// user_version update commit atomically so a failed upgrade can be retried.
/// </summary>
internal static class SqliteSchemaMigrator
{
    private sealed record Migration(int Version, string Id, string[] Commands);

    private static readonly Migration[] Migrations =
    [
        new(
            2,
            "20261202_0001_schema_migration_history",
            [
                """
                CREATE TABLE schema_migrations (
                    version INTEGER NOT NULL PRIMARY KEY CHECK (version > 0),
                    migration_id TEXT NOT NULL UNIQUE,
                    applied_at_utc_unix_ms INTEGER NOT NULL CHECK (applied_at_utc_unix_ms > 0)
                );
                """,
                """
                CREATE INDEX IX_schema_migrations_applied_at_utc
                    ON schema_migrations(applied_at_utc_unix_ms);
                """
            ])
    ];

    public static void ApplyPending(
        SqliteConnection connection,
        int currentVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        foreach (var migration in Migrations.Where(item => item.Version > currentVersion))
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var transaction = connection.BeginTransaction();
            foreach (var sql in migration.Commands)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }

            using (var historyCommand = connection.CreateCommand())
            {
                historyCommand.Transaction = transaction;
                historyCommand.CommandText = """
                    INSERT INTO schema_migrations (version, migration_id, applied_at_utc_unix_ms)
                    VALUES ($version, $migrationId, $appliedAt);
                    """;
                historyCommand.Parameters.AddWithValue("$version", migration.Version);
                historyCommand.Parameters.AddWithValue("$migrationId", migration.Id);
                historyCommand.Parameters.AddWithValue(
                    "$appliedAt",
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                historyCommand.ExecuteNonQuery();
            }

            using (var versionCommand = connection.CreateCommand())
            {
                versionCommand.Transaction = transaction;
                versionCommand.CommandText = $"PRAGMA user_version = {migration.Version};";
                versionCommand.ExecuteNonQuery();
            }

            transaction.Commit();
            currentVersion = migration.Version;
        }
    }
}

public sealed record EncryptedDatabaseBackupInfo(
    string FilePath,
    long SizeBytes,
    string Sha256,
    DateTimeOffset CreatedAtUtc);
