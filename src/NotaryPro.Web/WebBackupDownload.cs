namespace NotaryPro.Web;

// Reuses the same verified SQLite Online Backup API as WPF. Never accepts a server path.
// A completed HTTP response does not prove the browser saved a file to durable storage.
public sealed class WebBackupDownload(WebDatabaseSession session, ILogger<WebBackupDownload> logger)
{
    public const long MaximumDownloadBytes = 64L * 1024 * 1024;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task DownloadAsync(HttpContext context)
    {
        var token = context.RequestAborted;
        if (!await _gate.WaitAsync(0, token))
            throw new InvalidOperationException("A backup download is already running. Wait before retrying.");

        string? directory = null;
        try
        {
            var database = session.Database;
            // Staging stays alongside the configured test database, never in a public web root.
            // Unique owner-only directories also allow operators to identify leftovers after a process crash.
            var staging = Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, ".web-backup-staging");
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(staging);
            else Directory.CreateDirectory(staging, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            directory = Path.Combine(staging, Guid.NewGuid().ToString("N"));
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
            else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var path = Path.Combine(directory, "snapshot.db");
            var backup = await database.CreateEncryptedBackupAsync(path, token);
            // Bound the corresponding browser-side Blob/digest memory use. Never return a partial backup.
            if (backup.SizeBytes > MaximumDownloadBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                await context.Response.WriteAsJsonAsync(new { message = "النسخة تتجاوز حد تنزيل الويب (64 MiB). استخدم النسخ الأصلي في Windows؛ لم يبدأ تنزيل نسخة ناقصة." }, token);
                return;
            }

            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            context.Response.ContentType = "application/octet-stream";
            context.Response.ContentLength = backup.SizeBytes;
            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            context.Response.Headers.ContentDisposition = $"attachment; filename=ComptaOPN-backup-{timestamp}-{Guid.NewGuid():N}.db";
            context.Response.Headers["X-ComptaOPN-Backup-Sha256"] = backup.Sha256;
            await stream.CopyToAsync(context.Response.Body, token);
        }
        finally
        {
            if (directory is not null)
            {
                try { Directory.Delete(directory, recursive: true); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Do not log database paths or credentials. Aborted downloads also run cleanup.
                    logger.LogError("Unable to remove encrypted web backup staging directory ({ExceptionType}).", exception.GetType().Name);
                }
            }
            _gate.Release();
        }
    }
}
