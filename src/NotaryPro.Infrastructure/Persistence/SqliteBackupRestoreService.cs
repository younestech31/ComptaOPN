using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Restores a verified encrypted backup to a local database path. When a target
/// database already exists, it is moved to a unique pre-restore path first and
/// is never deleted by this service.
/// </summary>
public static class SqliteBackupRestoreService
{
    private const int MaximumSupportedSchemaVersion = 1;

    public static async Task<EncryptedDatabaseRestoreInfo> RestoreEncryptedBackupAsync(
        string backupPath,
        string destinationPath,
        string passphrase,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);

        var fullBackupPath = Path.GetFullPath(backupPath);
        var fullDestinationPath = Path.GetFullPath(destinationPath);

        if (string.Equals(fullBackupPath, fullDestinationPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The backup source and restore destination must be different files.");

        if (!File.Exists(fullBackupPath))
            throw new FileNotFoundException("The encrypted backup file does not exist.", fullBackupPath);

        EnsureNoSidecars(fullBackupPath, "backup source");

        var destinationDirectory = Path.GetDirectoryName(fullDestinationPath)
            ?? throw new ArgumentException("The restore destination must include a directory.", nameof(destinationPath));
        Directory.CreateDirectory(destinationDirectory);

        cancellationToken.ThrowIfCancellationRequested();
        var sourceHashBefore = await ComputeSha256Async(fullBackupPath, cancellationToken).ConfigureAwait(false);
        var temporaryPath = Path.Combine(
            destinationDirectory,
            $".{Path.GetFileName(fullDestinationPath)}.{Guid.NewGuid():N}.restore-partial");

        string? previousDatabasePath = null;
        try
        {
            await Task.Run(() =>
            {
                using var source = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(
                    fullBackupPath, passphrase);
                VerifyEncryptedDatabase(source, MaximumSupportedSchemaVersion);

                using var destination = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(
                    temporaryPath, passphrase);
                SetJournalMode(destination, "DELETE");
                source.BackupDatabase(destination);
                SetJournalMode(destination, "DELETE");
                VerifyEncryptedDatabase(destination, MaximumSupportedSchemaVersion);
            }, CancellationToken.None).ConfigureAwait(false);

            CleanupSidecars(temporaryPath);

            var temporaryInfo = new FileInfo(temporaryPath);
            if (!temporaryInfo.Exists || temporaryInfo.Length == 0)
                throw new InvalidDataException("The restored staging database is missing or empty.");

            var sourceHashAfter = await ComputeSha256Async(fullBackupPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(sourceHashBefore, sourceHashAfter, StringComparison.Ordinal))
                throw new InvalidDataException("The backup source changed during restore; the operation was aborted.");

            var stagingHash = await ComputeSha256Async(temporaryPath, cancellationToken).ConfigureAwait(false);
            var hadPreviousDatabase = File.Exists(fullDestinationPath);

            if (hadPreviousDatabase)
            {
                EnsureNoSidecars(fullDestinationPath, "existing destination database");

                using (SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(
                           fullDestinationPath, passphrase))
                {
                    // Authentication and header validation are required before moving the current database.
                }

                EnsureDatabaseFileIsUnlocked(fullDestinationPath);
                previousDatabasePath = GetUniquePreviousPath(fullDestinationPath);
                File.Move(fullDestinationPath, previousDatabasePath);
            }

            try
            {
                File.Move(temporaryPath, fullDestinationPath);
            }
            catch (Exception restoreException)
            {
                if (previousDatabasePath is not null && File.Exists(previousDatabasePath)
                    && !File.Exists(fullDestinationPath))
                {
                    try
                    {
                        File.Move(previousDatabasePath, fullDestinationPath);
                        previousDatabasePath = null;
                    }
                    catch (Exception rollbackException)
                    {
                        throw new AggregateException(
                            "Restore failed and the previous database could not be moved back. The preserved previous database path is included.",
                            restoreException,
                            rollbackException);
                    }
                }

                throw;
            }

            var restoredInfo = new FileInfo(fullDestinationPath);
            return new EncryptedDatabaseRestoreInfo(
                fullDestinationPath,
                previousDatabasePath,
                restoredInfo.Length,
                stagingHash,
                DateTimeOffset.UtcNow);
        }
        finally
        {
            CleanupSidecars(temporaryPath);
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static void VerifyEncryptedDatabase(SqliteConnection connection, int maximumSchemaVersion)
    {
        var cipher = ExecuteScalarString(connection, "PRAGMA cipher;");
        if (!string.Equals(cipher, "sqlcipher", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The database is not using the required SQLCipher-compatible cipher.");

        var legacy = ExecuteScalarString(connection, "PRAGMA legacy;");
        if (!string.Equals(legacy, "4", StringComparison.Ordinal))
            throw new InvalidDataException("The database is not using SQLCipher compatibility level 4.");

        var schemaVersionText = ExecuteScalarString(connection, "PRAGMA user_version;");
        if (!int.TryParse(
                schemaVersionText,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out var schemaVersion)
            || schemaVersion < 0
            || schemaVersion > maximumSchemaVersion)
        {
            throw new InvalidDataException(
                $"The backup schema version '{schemaVersionText}' is not supported by this application.");
        }

        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        using var reader = command.ExecuteReader();

        var rows = 0;
        while (reader.Read())
        {
            rows++;
            var result = reader.GetString(0);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Database integrity check failed: {result}");
        }

        if (rows != 1)
            throw new InvalidDataException("The database returned an unexpected integrity-check result.");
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
                $"The restored database journal mode is '{actual}', not '{expectedMode}'.");
    }

    private static string ExecuteScalarString(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(
            command.ExecuteScalar(),
            System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static void EnsureNoSidecars(string databasePath, string description)
    {
        if (File.Exists(databasePath + "-wal") || File.Exists(databasePath + "-shm"))
        {
            throw new IOException(
                $"The {description} has WAL sidecar files. Restore is refused rather than guessing whether they contain uncheckpointed data.");
        }
    }

    private static void EnsureDatabaseFileIsUnlocked(string databasePath)
    {
        using var exclusive = new FileStream(
            databasePath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);
    }

    private static string GetUniquePreviousPath(string destinationPath)
    {
        var candidate = $"{destinationPath}.pre-restore-{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}.db";
        if (!File.Exists(candidate))
            return candidate;

        return $"{destinationPath}.pre-restore-{Guid.NewGuid():N}.db";
    }

    private static async Task<string> ComputeSha256Async(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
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
}

public sealed record EncryptedDatabaseRestoreInfo(
    string DatabasePath,
    string? PreservedPreviousDatabasePath,
    long SizeBytes,
    string Sha256,
    DateTimeOffset RestoredAtUtc);
