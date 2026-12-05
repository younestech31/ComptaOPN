using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class PromoterPaymentChequeTests
{
    private const string Key = "Synthetic-Only-Promoter-Cheque-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task IssuesOneSdcChequeForApprovedBatch_AndReportReproducesApprovedLinesExactly()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var borrower = await AddPartyAsync(parties, "Synthetic Cheque Client", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Cheque Promoter", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-CHEQUE-FILE-001", clock);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var subledger = new SdcClientSubledgerService(parties, clock);
            var firstReceipt = await RegisterAndPostAsync(sdc, 100000m, "SYN-CHEQUE-RECEIPT-001");
            await subledger.AllocateReceiptAsync(
                borrower.Id, firstReceipt.Id, Money.FromDinars(75000m),
                new DateOnly(2026, 12, 5), "SYN-CHEQUE-ALLOC-001", null,
                CancellationToken, file.Id, promoter.Id, null,
                "SYN-CHEQUE-PROJECT-001", "SYN-CHEQUE-UNIT-001");

            var eligibility = new PromoterPaymentEligibilityService(
                new SqlitePromoterPaymentEligibilityRepository(database));
            var batchService = new PromoterPaymentBatchService(
                eligibility, new SqlitePromoterPaymentBatchRepository(database));
            var chequeService = new PromoterPaymentChequeService(
                batchService, new SqlitePromoterPaymentChequeRepository(database));

            var draft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.IssueAsync(
                draft.Id, "SYN-PROMOTER-CHEQUE-001", new DateOnly(2026, 12, 5), CancellationToken));

            var approved = await batchService.ApproveAsync(draft.Id, CancellationToken);
            Assert.Equal(PromoterPaymentBatchStatus.Approved, approved.Status);
            Assert.Equal(Money.FromDinars(75000m).Centimes, approved.TotalAmountCentimes);

            var cheque = await chequeService.IssueAsync(
                approved.Id, "SYN-PROMOTER-CHEQUE-001", new DateOnly(2026, 12, 5), CancellationToken);
            Assert.Equal(approved.Id, cheque.BatchId);
            Assert.Equal(approved.TreasuryAccountId, cheque.TreasuryAccountId);
            Assert.Equal("SDC", cheque.TreasuryAccountCode);
            Assert.Equal(promoter.Id, cheque.PayeePartyId);
            Assert.Equal("Synthetic Cheque Promoter", cheque.PayeeName);
            Assert.Equal(Money.FromDinars(75000m).Centimes, cheque.AmountCentimes);
            Assert.Equal("SYN-PROMOTER-CHEQUE-001", cheque.ChequeNumber);

            var lifecycle = await chequeService.GetLifecycleAsync(approved.Id, CancellationToken);
            Assert.NotNull(lifecycle);
            Assert.Equal(PromoterPaymentChequeStatus.Issued, lifecycle.Status);
            Assert.Collection(lifecycle.Events, item =>
            {
                Assert.Equal(PromoterPaymentChequeEventType.Issued, item.EventType);
                Assert.Equal(1, item.Sequence);
            });
            await Assert.ThrowsAsync<ArgumentException>(() => chequeService.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Delivered, null, null, null, CancellationToken));
            await chequeService.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Delivered,
                "SYN-PROMOTER-DELIVERY-001", null, null, CancellationToken);

            var pendingDisbursement = await sdc.RegisterPendingAsync(
                LedgerDirection.Disbursement,
                Money.FromDinars(75000m),
                new DateOnly(2026, 12, 5),
                "SYN-PROMOTER-DISBURSEMENT-001",
                null,
                CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Cleared,
                "SYN-PROMOTER-CLEARING-001", null, pendingDisbursement.Id, CancellationToken));
            await sdc.PostAsync(pendingDisbursement.Id, "SYN-PROMOTER-POSTED-DISBURSEMENT-001", CancellationToken);
            var balanceBeforeLifecycleClear = await sdc.GetPostedBalanceAsync(CancellationToken);
            await chequeService.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Cleared,
                "SYN-PROMOTER-CLEARING-001", null, pendingDisbursement.Id, CancellationToken);
            var clearedLifecycle = await chequeService.GetLifecycleAsync(approved.Id, CancellationToken);
            Assert.NotNull(clearedLifecycle);
            Assert.Equal(PromoterPaymentChequeStatus.Cleared, clearedLifecycle.Status);
            Assert.Equal(3, clearedLifecycle.Events.Count);
            Assert.Equal(balanceBeforeLifecycleClear, await sdc.GetPostedBalanceAsync(CancellationToken));

            var secondReceipt = await RegisterAndPostAsync(sdc, 100000m, "SYN-CHEQUE-RECEIPT-002");
            await subledger.AllocateReceiptAsync(
                borrower.Id, secondReceipt.Id, Money.FromDinars(75000m),
                new DateOnly(2026, 12, 5), "SYN-CHEQUE-ALLOC-002", null,
                CancellationToken, file.Id, promoter.Id, null,
                "SYN-CHEQUE-PROJECT-001", "SYN-CHEQUE-UNIT-001");
            var secondDraft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var secondApproved = await batchService.ApproveAsync(secondDraft.Id, CancellationToken);
            await chequeService.IssueAsync(
                secondApproved.Id, "SYN-PROMOTER-CHEQUE-002", new DateOnly(2026, 12, 5), CancellationToken);
            await chequeService.RecordLifecycleEventAsync(
                secondApproved.Id, PromoterPaymentChequeEventType.Delivered,
                "SYN-PROMOTER-DELIVERY-002", null, null, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.RecordLifecycleEventAsync(
                secondApproved.Id, PromoterPaymentChequeEventType.Cleared,
                "SYN-PROMOTER-CLEARING-002", null, pendingDisbursement.Id, CancellationToken));
            var secondLifecycle = await chequeService.GetLifecycleAsync(secondApproved.Id, CancellationToken);
            Assert.NotNull(secondLifecycle);
            Assert.Equal(PromoterPaymentChequeStatus.Delivered, secondLifecycle.Status);
            Assert.Equal(2, secondLifecycle.Events.Count);

            var report = await chequeService.GetReportAsync(approved.Id, CancellationToken);
            Assert.Equal(approved.Id, report.BatchId);
            Assert.Equal(approved.PromoterName, report.PromoterName);
            Assert.Equal("SDC", report.TreasuryAccountCode);
            Assert.Equal(approved.TotalAmountCentimes, report.TotalAmountCentimes);
            Assert.Equal(cheque.AmountCentimes, report.Cheque.AmountCentimes);
            var line = Assert.Single(report.Lines);
            Assert.Equal("Synthetic Cheque Client", line.ClientName);
            Assert.Equal("SYN-CHEQUE-FILE-001", line.OfficeFileReference);
            Assert.Equal("SYN-CHEQUE-PROJECT-001", line.ProjectReference);
            Assert.Equal("SYN-CHEQUE-UNIT-001", line.PropertyUnitReference);
            Assert.Equal("SYN-CHEQUE-RECEIPT-001", line.SourceReference);
            Assert.Equal(Money.FromDinars(75000m).Centimes, line.ProposedAmountCentimes);
            Assert.Equal(report.TotalAmountCentimes,
                report.Lines.Aggregate(0L, (sum, item) => checked(sum + item.ProposedAmountCentimes)));

            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.IssueAsync(
                approved.Id, "SYN-PROMOTER-CHEQUE-002", new DateOnly(2026, 12, 5), CancellationToken));

            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                using var update = connection.CreateCommand();
                update.CommandText = """
                    UPDATE promoter_payment_cheques
                    SET amount_centimes = amount_centimes + 1;
                    """;
                Assert.Throws<SqliteException>(() => update.ExecuteNonQuery());

                using var delete = connection.CreateCommand();
                delete.CommandText = "DELETE FROM promoter_payment_cheques;";
                Assert.Throws<SqliteException>(() => delete.ExecuteNonQuery());

                using var eventUpdate = connection.CreateCommand();
                eventUpdate.CommandText = "UPDATE promoter_payment_cheque_events SET notes = 'tampered';";
                Assert.Throws<SqliteException>(() => eventUpdate.ExecuteNonQuery());

                using var eventDelete = connection.CreateCommand();
                eventDelete.CommandText = "DELETE FROM promoter_payment_cheque_events;";
                Assert.Throws<SqliteException>(() => eventDelete.ExecuteNonQuery());
            }

            var reread = await chequeService.GetReportAsync(approved.Id, CancellationToken);
            Assert.Equal(report.TotalAmountCentimes, reread.Cheque.AmountCentimes);
            Assert.Equal(report.Cheque.ChequeNumber, reread.Cheque.ChequeNumber);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task ChequeNumberCannotBeReusedWithinSdcAccount()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var client = await AddPartyAsync(parties, "Synthetic Duplicate Cheque Client", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Duplicate Cheque Promoter", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-CHEQUE-FILE-002", clock);
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var subledger = new SdcClientSubledgerService(parties, clock);
            var eligibility = new PromoterPaymentEligibilityService(
                new SqlitePromoterPaymentEligibilityRepository(database));
            var batchService = new PromoterPaymentBatchService(
                eligibility, new SqlitePromoterPaymentBatchRepository(database));
            var chequeService = new PromoterPaymentChequeService(
                batchService, new SqlitePromoterPaymentChequeRepository(database));

            var firstReceipt = await RegisterAndPostAsync(sdc, 50000m, "SYN-CHEQUE-DUP-RECEIPT-001");
            await subledger.AllocateReceiptAsync(
                client.Id, firstReceipt.Id, Money.FromDinars(20000m),
                new DateOnly(2026, 12, 5), "SYN-CHEQUE-DUP-ALLOC-001", null,
                CancellationToken, file.Id, promoter.Id, null, "SYN-DUP-PROJECT", "SYN-DUP-UNIT");
            var firstDraft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var firstApproved = await batchService.ApproveAsync(firstDraft.Id, CancellationToken);
            await chequeService.IssueAsync(
                firstApproved.Id, "SYN-DUPLICATE-CHEQUE-001", new DateOnly(2026, 12, 5), CancellationToken);

            var secondReceipt = await RegisterAndPostAsync(sdc, 40000m, "SYN-CHEQUE-DUP-RECEIPT-002");
            await subledger.AllocateReceiptAsync(
                client.Id, secondReceipt.Id, Money.FromDinars(15000m),
                new DateOnly(2026, 12, 5), "SYN-CHEQUE-DUP-ALLOC-002", null,
                CancellationToken, file.Id, promoter.Id, null, "SYN-DUP-PROJECT", "SYN-DUP-UNIT");
            var secondDraft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var secondApproved = await batchService.ApproveAsync(secondDraft.Id, CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.IssueAsync(
                secondApproved.Id, "SYN-DUPLICATE-CHEQUE-001", new DateOnly(2026, 12, 5), CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static async Task<Party> AddPartyAsync(
        SqliteSdcClientSubledgerRepository repository,
        string name,
        PartyType partyType,
        FixedClock clock)
    {
        var party = Party.Create(name, partyType, null, clock.UtcNow);
        await repository.AddPartyAsync(party, CancellationToken);
        return party;
    }

    private static async Task<OfficeFile> AddFileAsync(
        SqliteOfficeDatabase database,
        string reference,
        FixedClock clock)
    {
        var file = OfficeFile.Create(reference, "Synthetic promoter cheque file",
            new DateOnly(2026, 12, 2), clock.UtcNow);
        await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);
        return file;
    }

    private static async Task<LedgerEntry> RegisterAndPostAsync(
        ISdcLedgerService service,
        decimal amount,
        string reference)
    {
        var entry = await service.RegisterPendingAsync(
            LedgerDirection.Receipt, Money.FromDinars(amount),
            new DateOnly(2026, 12, 2), reference, null, CancellationToken);
        return await service.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-PromoterCheque-Tests", Guid.NewGuid().ToString("N"), "office.db");

    private static void DeleteDatabaseFiles(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var file = path + suffix;
            if (File.Exists(file))
                File.Delete(file);
        }
        Directory.Delete(directory, recursive: false);
        var parent = Path.GetDirectoryName(directory);
        if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent)
            && !Directory.EnumerateFileSystemEntries(parent).Any())
            Directory.Delete(parent);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
