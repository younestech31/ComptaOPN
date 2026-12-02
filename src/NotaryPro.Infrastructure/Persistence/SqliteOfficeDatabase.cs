using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Serializes access to the single-user local database. The passphrase is held
/// only in process memory and is never written to settings or a connection file.
/// </summary>
public sealed class SqliteOfficeDatabase : IDisposable
{
    private const int CurrentSchemaVersion = 1;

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

                if (schemaVersion > CurrentSchemaVersion)
                {
                    throw new InvalidOperationException(
                        $"The database schema version ({schemaVersion}) is newer than this application supports ({CurrentSchemaVersion}).");
                }

                await context.Database.EnsureCreatedAsync(cancellationToken);

                if (schemaVersion == 0)
                {
                    await context.Database.ExecuteSqlRawAsync(
                        $"PRAGMA user_version = {CurrentSchemaVersion};",
                        cancellationToken);
                }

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

    public void Dispose()
    {
        if (_disposed)
            return;

        _passphrase = null;
        _disposed = true;
    }
}
