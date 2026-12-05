using System.Security.Cryptography;
using System.Text;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Web;

// One office and one encrypted test database per process, not a multi-tenant server.
// The passphrase remains inside the existing SqliteOfficeDatabase object in memory.
public sealed class WebDatabaseSession : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _path;
    private readonly string? _setupToken;
    private readonly FileStream _processLock;
    private SqliteOfficeDatabase? _database;

    public WebDatabaseSession(IConfiguration configuration, IHostEnvironment environment)
    {
        _path = Path.GetFullPath(configuration["ComptaOPN:DatabasePath"]
            ?? Path.Combine(environment.ContentRootPath, "../../local-data/web/office.db"));
        _setupToken = configuration["ComptaOPN:SetupToken"];
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        // Refuse a second web process using the same test database.
        _processLock = new FileStream(_path + ".web.lock", FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }

    public bool RequiresSetup => !File.Exists(_path);
    public SqliteOfficeDatabase Database => _database
        ?? throw new InvalidOperationException("The encrypted database is locked. Sign in again.");

    public async Task UnlockAsync(string? passphrase, string? setupToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(passphrase) || passphrase.Length is < 12 or > 1024)
            throw new WebLoginException();

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (RequiresSetup && (_setupToken is null || _setupToken.Length < 32
                || !CryptographicOperations.FixedTimeEquals(
                    SHA256.HashData(Encoding.UTF8.GetBytes(_setupToken)),
                    SHA256.HashData(Encoding.UTF8.GetBytes(setupToken ?? string.Empty)))))
                throw new WebLoginException();

            if (_database is not null)
            {
                // Never accept a new browser just because another browser unlocked the process.
                using var verification = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(_path, passphrase);
                return;
            }

            var candidate = new SqliteOfficeDatabase(_path, passphrase);
            try
            {
                await candidate.InitializeAsync(cancellationToken);
                _database = candidate;
            }
            catch
            {
                candidate.Dispose();
                throw;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception) when (exception is not WebLoginException)
        {
            // Do not reveal provider errors, paths or key material to an unauthenticated browser.
            throw new WebLoginException();
        }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        _database?.Dispose();
        _processLock.Dispose();
        _gate.Dispose();
    }
}

public sealed class WebLoginException : Exception { }
