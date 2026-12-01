using Microsoft.Data.Sqlite;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Fails closed unless the active native SQLite provider reports SQLCipher.
/// Never call this class with a plain SQLite provider.
/// </summary>
public static class SqlCipherRuntimeGuard
{
    public static string VerifyProvider()
    {
        using var probe = new SqliteConnection("Data Source=:memory:;Pooling=False");
        probe.Open();

        using var command = probe.CreateCommand();
        command.CommandText = "PRAGMA cipher_version;";
        var version = Convert.ToString(command.ExecuteScalar());

        if (string.IsNullOrWhiteSpace(version))
        {
            throw new InvalidOperationException(
                "SQLCipher is not available. The application refuses to create or open a database file.");
        }

        return version.Trim();
    }

    public static SqliteConnection OpenExistingEncryptedDatabase(string databasePath, string passphrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);

        _ = VerifyProvider();

        if (!File.Exists(databasePath))
        {
            throw new FileNotFoundException("The encrypted database does not exist.", databasePath);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(databasePath),
            Mode = SqliteOpenMode.ReadWrite,
            Password = passphrase,
            Pooling = false,
            DefaultTimeout = 5
        };

        var connection = new SqliteConnection(builder.ToString());

        try
        {
            connection.Open();
            VerifyConnection(connection);
            ConfigureConnection(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public static SqliteConnection CreateNewEncryptedDatabase(string databasePath, string passphrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);

        _ = VerifyProvider();

        var fullPath = Path.GetFullPath(databasePath);
        if (File.Exists(fullPath))
        {
            throw new IOException("Refusing to overwrite an existing database file.");
        }

        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Password = passphrase,
            Pooling = false,
            DefaultTimeout = 5
        };

        var connection = new SqliteConnection(builder.ToString());

        try
        {
            connection.Open();
            VerifyConnection(connection);
            ConfigureConnection(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();

            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }

            throw;
        }
    }

    private static void VerifyConnection(SqliteConnection connection)
    {
        using var cipherCommand = connection.CreateCommand();
        cipherCommand.CommandText = "PRAGMA cipher_version;";
        var cipherVersion = Convert.ToString(cipherCommand.ExecuteScalar());

        if (string.IsNullOrWhiteSpace(cipherVersion))
        {
            throw new InvalidOperationException("The opened database connection is not backed by SQLCipher.");
        }

        using var integrityCommand = connection.CreateCommand();
        integrityCommand.CommandText = "SELECT count(*) FROM sqlite_master;";
        _ = integrityCommand.ExecuteScalar();
    }

    private static void ConfigureConnection(SqliteConnection connection)
    {
        Execute(connection, "PRAGMA foreign_keys = ON;");
        Execute(connection, "PRAGMA recursive_triggers = ON;");
        Execute(connection, "PRAGMA synchronous = FULL;");

        using var journalCommand = connection.CreateCommand();
        journalCommand.CommandText = "PRAGMA journal_mode = WAL;";
        var journalMode = Convert.ToString(journalCommand.ExecuteScalar());

        if (!string.Equals(journalMode, "wal", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("SQLite did not enter WAL mode.");
        }
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
