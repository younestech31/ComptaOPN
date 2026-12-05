using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using NotaryPro.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace NotaryPro.Web.Tests;

// These are real HTTP-to-Application-to-encrypted-SQLite tests, not mocked repositories.
public sealed class WebWorkflowTests
{
    private const string Passphrase = "Synthetic-web-test-passphrase-2026";
    private const string SetupToken = "synthetic-only-bootstrap-token-for-tests-00000001";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FilesAndBothLedgersPersistAcrossHostRestart_WithEncryptedStorage()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ComptaOPN-Web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "office.db");
        Guid fileId;
        try
        {
            using (var factory = new OfficeFactory(path))
            using (var client = factory.Browser())
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/workspace", Token)).StatusCode);
                await Unlock(client);
                var initial = await Read(client, "/api/workspace");
                Assert.Empty(initial.GetProperty("files").EnumerateArray());
                Assert.Equal("0", initial.GetProperty("opn").GetProperty("balanceCentimes").GetString());
                var file = await Write(client, "/api/files", new { reference = "SYN-WEB-001", title = "Synthetic test file", openedOn = "2026-12-05" }, HttpStatusCode.Created);
                fileId = file.GetProperty("id").GetGuid();
                Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/files",
                    new { reference = "SYN-WEB-001", title = "Duplicate synthetic file", openedOn = "2026-12-05" }, Token)).StatusCode);

                var receipt = await Write(client, "/api/ledgers/OPN", Entry("Receipt", "100.25"));
                var receiptId = receipt.GetProperty("id").GetGuid();
                Assert.Equal("PendingEvidence", receipt.GetProperty("status").GetString());
                Assert.Equal("0", (await Read(client, "/api/ledgers/OPN")).GetProperty("balanceCentimes").GetString());
                Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/api/ledgers/SDC/{receiptId}/post",
                    new { evidenceReference = "SYN-WRONG-ACCOUNT" }, Token)).StatusCode);
                Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/ledgers/OPN/{receiptId}/post",
                    new { evidenceReference = " " }, Token)).StatusCode);
                await Write(client, $"/api/ledgers/OPN/{receiptId}/post", new { evidenceReference = "SYN-EVIDENCE-OPN" });
                Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/ledgers/OPN/{receiptId}/post",
                    new { evidenceReference = "SYN-REPEATED" }, Token)).StatusCode);
                var payment = await Write(client, "/api/ledgers/OPN", Entry("Disbursement", "20.10"));
                await Write(client, $"/api/ledgers/OPN/{payment.GetProperty("id").GetGuid()}/post", new { evidenceReference = "SYN-PAYMENT" });
                var sdc = await Write(client, "/api/ledgers/SDC", Entry("Receipt", "500.01"));
                await Write(client, $"/api/ledgers/SDC/{sdc.GetProperty("id").GetGuid()}/post", new { evidenceReference = "SYN-EVIDENCE-SDC" });
                await Write(client, $"/api/files/{fileId}/close", new { });
                Assert.Equal("8015", (await Read(client, "/api/ledgers/OPN")).GetProperty("balanceCentimes").GetString());
                Assert.Equal("50001", (await Read(client, "/api/ledgers/SDC")).GetProperty("balanceCentimes").GetString());
            }

            // A new process-equivalent host has no live DbContext, database session or browser cookies.
            using (var factory = new OfficeFactory(path))
            using (var client = factory.Browser())
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/files", Token)).StatusCode);
                await Unlock(client);
                var workspace = await Read(client, "/api/workspace");
                var savedFile = Assert.Single(workspace.GetProperty("files").EnumerateArray());
                Assert.Equal(fileId, savedFile.GetProperty("id").GetGuid());
                Assert.Equal("Closed", savedFile.GetProperty("status").GetString());
                Assert.Equal("8015", workspace.GetProperty("opn").GetProperty("balanceCentimes").GetString());
                Assert.Equal("50001", workspace.GetProperty("sdc").GetProperty("balanceCentimes").GetString());
                await Write(client, $"/api/files/{fileId}/archive", new { });
                Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/session/logout", null, Token)).StatusCode);
                Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/workspace", Token)).StatusCode);
            }
            var bytes = await File.ReadAllBytesAsync(path, Token);
            Assert.False(bytes.AsSpan(0, 16).SequenceEqual(Encoding.ASCII.GetBytes("SQLite format 3\0")));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task RejectsMissingBootstrap_WrongPassword_CrossSiteRequests_AndInvalidAmounts()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ComptaOPN-Web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "office.db");
        try
        {
            using var factory = new OfficeFactory(path);
            using var client = factory.Browser();
            var session = await Read(client, "/api/session");
            Assert.True(session.GetProperty("requiresSetup").GetBoolean());
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/session/unlock",
                new { passphrase = Passphrase }, Token)).StatusCode);
            Assert.False(File.Exists(path));
            using (var noHeader = factory.CreateClient())
            {
                Assert.Equal(HttpStatusCode.Forbidden, (await noHeader.PostAsJsonAsync("/api/session/unlock",
                    new { passphrase = Passphrase, setupToken = SetupToken }, Token)).StatusCode);
            }
            await Unlock(client);
            using (var anotherBrowser = factory.Browser())
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await anotherBrowser.PostAsJsonAsync("/api/session/unlock",
                    new { passphrase = "Synthetic-wrong-password" }, Token)).StatusCode);
                Assert.Equal(HttpStatusCode.Unauthorized, (await anotherBrowser.GetAsync("/api/workspace", Token)).StatusCode);
            }
            using (var crossSite = new HttpRequestMessage(HttpMethod.Post, "/api/ledgers/OPN"))
            {
                crossSite.Headers.Add("Origin", "https://unrelated.invalid");
                crossSite.Content = JsonContent.Create(Entry("Receipt", "10.00"));
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(crossSite, Token)).StatusCode);
            }
            foreach (var amount in new[] { "-1", "0", "1.001", "1e3", "9000000000000000000" })
            {
                Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/ledgers/OPN", Entry("Receipt", amount), Token)).StatusCode);
            }
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/ledgers/SDC", Entry("Undefined", "1"), Token)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/ledgers/UNKNOWN", Token)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/ledgers/OPN",
                new { direction = "Receipt", amountInDinars = "10", occurredOn = "0001-01-01" }, Token)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/not-an-endpoint", Token)).StatusCode);
            Assert.Equal("0", (await Read(client, "/api/ledgers/OPN")).GetProperty("balanceCentimes").GetString());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task DesktopBridgeUsesTheSharedCommands_RejectsReadonlyAndStaleState_AndKeepsBrowserInputsSeparate()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ComptaOPN-Desktop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using var factory = new OfficeFactory(Path.Combine(directory, "office.db"));
            using var client = factory.Browser();
            await Unlock(client);
            var state = await Read(client, "/api/desktop/state");
            Assert.False(state.GetProperty("parityVerified").GetBoolean());
            Assert.Equal(48, state.GetProperty("commands").EnumerateObject().Count());
            Assert.False(state.GetProperty("commands").GetProperty("PrintPromoterPaymentReportCommand").GetBoolean());
            var revision = state.GetProperty("revision").GetInt64();
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/desktop/action", new
            {
                revision, inputs = new Dictionary<string, object?> { ["OpnBalanceText"] = "999999.99" }, command = (string?)null
            }, Token)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/desktop/action", new
            {
                revision = -1, inputs = new { NewFileTitle = "stale" }, command = "CreateFileCommand"
            }, Token)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/desktop/action", new
            {
                revision, inputs = new { }, command = "PrintPromoterPaymentReportCommand"
            }, Token)).StatusCode);
            state = await Write(client, "/api/desktop/action", new
            {
                revision, inputs = new { NewFileReference = "SYN-SHARED-001", NewFileTitle = "Synthetic shared-VM file", NewFileDate = "2026-12-05T00:00:00" },
                command = "CreateFileCommand"
            });
            Assert.Single(state.GetProperty("values").GetProperty("Files").EnumerateArray());
            state = await Write(client, "/api/desktop/action", new
            {
                revision = state.GetProperty("revision").GetInt64(),
                inputs = new { OpnAmountText = "100.25", OpnDate = "2026-12-05T00:00:00", SelectedOpnDirection = "Receipt", OpnReference = "SYN-SHARED-OPN" },
                command = "RegisterOpnEntryCommand"
            });
            Assert.Equal("0,00", state.GetProperty("values").GetProperty("OpnBalanceText").GetString());
            var entry = Assert.Single(state.GetProperty("values").GetProperty("OpnEntries").EnumerateArray());
            state = await Write(client, "/api/desktop/action", new
            {
                revision = state.GetProperty("revision").GetInt64(),
                inputs = new { SelectedOpnEntryId = entry.GetProperty("id").GetGuid(), OpnEvidenceReference = "SYN-SHARED-EVIDENCE" },
                command = "PostSelectedOpnEntryCommand"
            });
            Assert.Equal("100,25", state.GetProperty("values").GetProperty("OpnBalanceText").GetString());
            Assert.Equal("0,00", state.GetProperty("values").GetProperty("SdcBalanceText").GetString());
            Assert.False(state.GetProperty("commands").GetProperty("PostSelectedOpnEntryCommand").GetBoolean());
            state = await Write(client, "/api/desktop/action", new
            {
                revision = state.GetProperty("revision").GetInt64(),
                inputs = new { NewFileTitle = "Synthetic unsaved presentation input" }, command = (string?)null
            });
            using var secondBrowser = factory.Browser();
            await Unlock(secondBrowser);
            var other = await Read(secondBrowser, "/api/desktop/state");
            Assert.Equal(string.Empty, other.GetProperty("values").GetProperty("NewFileTitle").GetString());
            Assert.Equal("100,25", other.GetProperty("values").GetProperty("OpnBalanceText").GetString());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task DownloadedBackupIsEncrypted_HashVerified_AndRestoresTheActualRecords()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ComptaOPN-WebBackup-Test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "office.db");
            using var factory = new OfficeFactory(path);
            using var client = factory.Browser();
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/backups/download", null, Token)).StatusCode);
            await Unlock(client);
            using (var noHeader = factory.CreateClient())
                Assert.Equal(HttpStatusCode.Forbidden, (await noHeader.PostAsync("/api/backups/download", null, Token)).StatusCode);
            using (var crossSite = new HttpRequestMessage(HttpMethod.Post, "/api/backups/download"))
            {
                crossSite.Headers.Add("Origin", "https://unrelated.invalid");
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(crossSite, Token)).StatusCode);
            }
            var file = await Write(client, "/api/files", new { reference = "SYN-BACKUP-001", title = "Synthetic backup file", openedOn = "2026-12-05" }, HttpStatusCode.Created);
            var opn = await Write(client, "/api/ledgers/OPN", Entry("Receipt", "100.25"));
            await Write(client, $"/api/ledgers/OPN/{opn.GetProperty("id").GetGuid()}/post", new { evidenceReference = "SYN-BACKUP-OPN" });
            await Write(client, "/api/ledgers/SDC", Entry("Receipt", "55.01")); // Still pending: must not enter the posted balance.

            using var response = await client.PostAsync("/api/backups/download", null, Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/octet-stream", response.Content.Headers.ContentType?.MediaType);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var bytes = await response.Content.ReadAsByteArrayAsync(Token);
            Assert.Equal(bytes.LongLength, response.Content.Headers.ContentLength);
            Assert.InRange(bytes.LongLength, 1, NotaryPro.Web.WebBackupDownload.MaximumDownloadBytes);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), Assert.Single(response.Headers.GetValues("X-ComptaOPN-Backup-Sha256")));
            Assert.Matches(@"^ComptaOPN-backup-\d{8}-\d{6}-[a-f0-9]{32}\.db$", response.Content.Headers.ContentDisposition!.FileName!);
            Assert.False(bytes.AsSpan(0, 16).SequenceEqual(Encoding.ASCII.GetBytes("SQLite format 3\0")));
            var staging = Path.Combine(directory, ".web-backup-staging");
            Assert.Empty(Directory.EnumerateFileSystemEntries(staging));

            var downloaded = Path.Combine(directory, "downloaded.db");
            await File.WriteAllBytesAsync(downloaded, bytes, Token);
            Assert.ThrowsAny<Exception>(() =>
            {
                using var rejected = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(downloaded, "Synthetic-WRONG-backup-key-2026");
            });
            var rejectedDestination = Path.Combine(directory, "wrong-key-restore.db");
            await Assert.ThrowsAnyAsync<Exception>(() => SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                downloaded, rejectedDestination, "Synthetic-WRONG-backup-key-2026", Token));
            Assert.False(File.Exists(rejectedDestination));
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(downloaded, Token))));
            var restored = Path.Combine(directory, "restored.db");
            await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(downloaded, restored, Passphrase, Token);
            using var restoredFactory = new OfficeFactory(restored);
            using var restoredBrowser = restoredFactory.Browser();
            await Unlock(restoredBrowser);
            var workspace = await Read(restoredBrowser, "/api/workspace");
            Assert.Equal(file.GetProperty("id").GetGuid(), Assert.Single(workspace.GetProperty("files").EnumerateArray()).GetProperty("id").GetGuid());
            Assert.Equal("10025", workspace.GetProperty("opn").GetProperty("balanceCentimes").GetString());
            Assert.Equal("0", workspace.GetProperty("sdc").GetProperty("balanceCentimes").GetString());
            Assert.Equal("PendingEvidence", Assert.Single(workspace.GetProperty("sdc").GetProperty("entries").EnumerateArray()).GetProperty("status").GetString());
            // Backup does not mutate live records, and the gate is reusable for a second verified snapshot.
            using var second = await client.PostAsync("/api/backups/download", null, Token);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.Equal("10025", (await Read(client, "/api/ledgers/OPN")).GetProperty("balanceCentimes").GetString());
            Assert.Empty(Directory.EnumerateFileSystemEntries(staging));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task BackupGateAndStagingRecoverAfterAbortedAndFailedResponseWrites()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ComptaOPN-Backup-Abort-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using var factory = new OfficeFactory(Path.Combine(directory, "office.db"));
            using var client = factory.Browser();
            await Unlock(client);
            var backup = factory.Services.GetRequiredService<NotaryPro.Web.WebBackupDownload>();
            using var abort = CancellationTokenSource.CreateLinkedTokenSource(Token);
            await using var blocked = new ControlledBackupStream();
            var context = new DefaultHttpContext { RequestAborted = abort.Token };
            context.Response.Body = blocked;
            var inFlight = backup.DownloadAsync(context);
            try
            {
                await blocked.Writing.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
                using var concurrent = await client.PostAsync("/api/backups/download", null, Token);
                Assert.Equal(HttpStatusCode.Conflict, concurrent.StatusCode);
                Assert.Single(Directory.EnumerateDirectories(Path.Combine(directory, ".web-backup-staging")));
            }
            finally
            {
                abort.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => inFlight);
            }
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(directory, ".web-backup-staging")));

            await using var broken = new ControlledBackupStream { FailWrite = true };
            broken.Release.TrySetResult();
            var brokenContext = new DefaultHttpContext { RequestAborted = Token };
            brokenContext.Response.Body = broken;
            await Assert.ThrowsAsync<IOException>(() => backup.DownloadAsync(brokenContext));
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(directory, ".web-backup-staging")));
            using var recovered = await client.PostAsync("/api/backups/download", null, Token);
            Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(directory, ".web-backup-staging")));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task OversizedEncryptedSnapshotReturnsAnError_NotAPartialDownload()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ComptaOPN-Backup-Limit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "office.db");
            using var factory = new OfficeFactory(path);
            using var client = factory.Browser();
            await Unlock(client);
            // Temporary CI-only payload in a REAL encrypted database; no file is kept in the repository.
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Passphrase))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE TABLE SyntheticBackupLimitProbe (Payload BLOB NOT NULL); INSERT INTO SyntheticBackupLimitProbe VALUES (zeroblob(67108864));";
                await command.ExecuteNonQueryAsync(Token);
            }
            using var response = await client.PostAsync("/api/backups/download", null, Token);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.Null(response.Content.Headers.ContentDisposition);
            Assert.False(response.Headers.Contains("X-ComptaOPN-Backup-Sha256"));
            Assert.Contains("64 MiB", (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("message").GetString());
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(directory, ".web-backup-staging")));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task BackupFailureBeforeFirstByteReturnsJsonWithoutAttachmentOrVerifiedHashHeaders()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ComptaOPN-Backup-Error-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using var office = new OfficeFactory(Path.Combine(directory, "office.db"));
            using var factory = office.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(new FailBackupResponseStartupFilter())));
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
            client.DefaultRequestHeaders.Add("X-ComptaOPN", "1");
            await Unlock(client);
            using var response = await client.PostAsync("/api/backups/download", null, Token);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.Null(response.Content.Headers.ContentDisposition);
            Assert.False(response.Headers.Contains("X-ComptaOPN-Backup-Sha256"));
            Assert.False(string.IsNullOrWhiteSpace((await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("message").GetString()));
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(directory, ".web-backup-staging")));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private sealed class FailBackupResponseStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, continuation) =>
            {
                var original = context.Response.Body;
                if (context.Request.Path == "/api/backups/download")
                    context.Response.Body = new FailFirstWriteStream(original);
                try { await continuation(); }
                finally { context.Response.Body = original; }
            });
            next(app);
        };
    }

    private sealed class FailFirstWriteStream(Stream inner) : Stream
    {
        private bool _failed;
        private void FailOnce()
        {
            if (_failed) return;
            _failed = true;
            throw new IOException("Synthetic first response byte failure.");
        }
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count)
        {
            FailOnce();
            inner.Write(buffer, offset, count);
        }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            FailOnce();
            await inner.WriteAsync(buffer, cancellationToken);
        }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    // Only the transport is controlled; database snapshots still use the real encrypted SQLite provider.
    private sealed class ControlledBackupStream : MemoryStream
    {
        public TaskCompletionSource Writing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool FailWrite { get; init; }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Writing.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            if (FailWrite) throw new IOException("Synthetic response write failure.");
            base.Write(buffer.Span);
        }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    private static object Entry(string direction, string amount) => new
    {
        direction, amountInDinars = amount, occurredOn = "2026-12-05", reference = "SYN-WEB-LEDGER"
    };

    private static async Task Unlock(HttpClient client)
    {
        _ = await Write(client, "/api/session/unlock", new { passphrase = Passphrase, setupToken = SetupToken });
    }

    private static async Task<JsonElement> Read(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    private static async Task<JsonElement> Write(HttpClient client, string path, object payload, HttpStatusCode expected = HttpStatusCode.OK)
    {
        // Preserve exact XAML binding keys, as JSON.stringify does in the browser.
        // HttpClient's default Web naming policy otherwise rewrites anonymous inputs to camelCase.
        using var response = await client.PostAsJsonAsync(path, payload, new JsonSerializerOptions(), Token);
        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    private sealed class OfficeFactory(string path) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseEnvironment("Development").ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Logging:LogLevel:Default"] = "Warning",
                    ["ComptaOPN:DatabasePath"] = path,
                    ["ComptaOPN:SetupToken"] = SetupToken
                }));

        public HttpClient Browser()
        {
            var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
            client.DefaultRequestHeaders.Add("X-ComptaOPN", "1");
            return client;
        }
    }
}
