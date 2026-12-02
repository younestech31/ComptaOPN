using NotaryPro.Application.Exceptions;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class SqliteRepositoriesIntegrationTests
{
    [Fact]
    public async Task Repositories_PersistFilesMovementsAndPartiesAcrossDatabaseReopen()
    {
        var path = NewDatabasePath();
        const string key = "Synthetic-Only-Integration-Key-2026";
        var openedOn = new DateOnly(2026, 12, 2);
        var now = DateTimeOffset.UtcNow;

        try
        {
            Guid fileId;
            Guid movementId;
            Guid partyId;

            using (var database = new SqliteOfficeDatabase(path, key))
            {
                await database.InitializeAsync();

                var files = new SqliteOfficeFileRepository(database);
                var movements = new SqliteCashMovementRepository(database);
                var parties = new SqliteOfficePartyRepository(database);

                var file = OfficeFile.Create("SYN-INT-001", "Synthetic integration file", openedOn, now);
                await files.AddAsync(file);
                fileId = file.Id;

                var movement = CashMovement.Create(
                    file.Id,
                    MovementKind.Receipt,
                    PaymentMethod.BankTransfer,
                    FundPool.ThirdParty,
                    Money.FromDinars(1250.75m),
                    openedOn,
                    "SYNTHETIC-RECEIPT",
                    "Synthetic test record only",
                    now);
                await movements.AddAsync(movement);
                movementId = movement.Id;

                var party = OfficeParty.Create(
                    file.Id,
                    "Synthetic test party",
                    OfficePartyRole.Buyer,
                    now);
                await parties.AddAsync(party);
                partyId = party.Id;

                var loadedFile = await files.GetByIdAsync(fileId);
                Assert.NotNull(loadedFile);
                Assert.Equal(file.Reference, loadedFile.Reference);
                Assert.Equal(file.Status, loadedFile.Status);

                var loadedMovement = await movements.GetByIdAsync(movementId);
                Assert.NotNull(loadedMovement);
                Assert.Equal(125075L, loadedMovement.Amount.Centimes);
                Assert.Equal(MovementSettlementStatus.Pending, loadedMovement.SettlementStatus);

                var loadedParty = Assert.Single(await parties.ListAsync());
                Assert.Equal(partyId, loadedParty.Id);
            }

            using (var reopenedDatabase = new SqliteOfficeDatabase(path, key))
            {
                await reopenedDatabase.InitializeAsync();

                var files = new SqliteOfficeFileRepository(reopenedDatabase);
                var movements = new SqliteCashMovementRepository(reopenedDatabase);
                var parties = new SqliteOfficePartyRepository(reopenedDatabase);

                var restoredFile = await files.GetByIdAsync(fileId);
                var restoredMovement = await movements.GetByIdAsync(movementId);
                var restoredParty = Assert.Single(await parties.ListAsync());

                Assert.NotNull(restoredFile);
                Assert.Equal("SYN-INT-001", restoredFile.Reference);
                Assert.NotNull(restoredMovement);
                Assert.Equal(125075L, restoredMovement.Amount.Centimes);
                Assert.Equal(MovementSettlementStatus.Pending, restoredMovement.SettlementStatus);
                Assert.Equal(partyId, restoredParty.Id);

                restoredMovement.ConfirmSettlement("SYNTHETIC-PROOF-001", DateTimeOffset.UtcNow);
                await movements.UpdateAsync(restoredMovement);

                var confirmed = await movements.GetByIdAsync(movementId);
                Assert.NotNull(confirmed);
                Assert.Equal(MovementSettlementStatus.Confirmed, confirmed.SettlementStatus);
                Assert.Equal("SYNTHETIC-PROOF-001", confirmed.SettlementNote);
                Assert.NotNull(confirmed.SettledAtUtc);
            }

            using (var finalDatabase = new SqliteOfficeDatabase(path, key))
            {
                await finalDatabase.InitializeAsync();
                var movements = new SqliteCashMovementRepository(finalDatabase);
                var finalMovement = await movements.GetByIdAsync(movementId);

                Assert.NotNull(finalMovement);
                Assert.Equal(MovementSettlementStatus.Confirmed, finalMovement.SettlementStatus);
            }
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task OfficeFileRepository_RejectsDuplicateReferencesIgnoringCase()
    {
        var path = NewDatabasePath();
        const string key = "Synthetic-Only-Integration-Key-2026";

        try
        {
            using var database = new SqliteOfficeDatabase(path, key);
            await database.InitializeAsync();

            var repository = new SqliteOfficeFileRepository(database);
            var date = new DateOnly(2026, 12, 2);
            var now = DateTimeOffset.UtcNow;

            await repository.AddAsync(OfficeFile.Create("SYN-DUP-001", "Synthetic A", date, now));

            await Assert.ThrowsAsync<DuplicateOfficeFileReferenceException>(() =>
                repository.AddAsync(OfficeFile.Create("syn-dup-001", "Synthetic B", date, now)));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-Repository-Tests", Guid.NewGuid().ToString("N"), "office.db");

    private static void DeleteDatabaseFiles(string databasePath)
    {
        var directory = Path.GetDirectoryName(databasePath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var file = databasePath + suffix;
            if (File.Exists(file))
                File.Delete(file);
        }

        Directory.Delete(directory, recursive: false);
        var parent = Path.GetDirectoryName(directory);
        if (!string.IsNullOrWhiteSpace(parent)
            && Directory.Exists(parent)
            && !Directory.EnumerateFileSystemEntries(parent).Any())
            Directory.Delete(parent);
    }
}
