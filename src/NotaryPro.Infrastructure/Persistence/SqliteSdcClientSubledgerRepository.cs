using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteSdcClientSubledgerRepository(
    SqliteOfficeDatabase database) : ISdcClientSubledgerRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<Guid> GetSdcAccountIdAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var id = await context.TreasuryAccounts.AsNoTracking()
                .Where(account => account.Code == TreasuryAccountCode.SDC && account.IsActive)
                .Select(account => account.Id)
                .SingleOrDefaultAsync(token);
            return id == Guid.Empty
                ? throw new InvalidOperationException("The SDC treasury account is missing or inactive.")
                : id;
        }, cancellationToken);

    public Task AddPartyAsync(Party party, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(party);
        return _database.WithContextAsync(async (context, token) =>
        {
            context.Parties.Add(ToRecord(party));
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<Party?> GetPartyAsync(Guid partyId, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.Parties.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == partyId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<Party>> ListPartiesAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<Party>>(async (context, token) =>
        {
            var records = await context.Parties.AsNoTracking()
                .OrderBy(item => item.DisplayName)
                .ThenBy(item => item.Id)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<LedgerEntry?> GetSdcLedgerEntryAsync(
        Guid ledgerEntryId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetSdcAccountIdAsync(context, token);
            var record = await context.LedgerEntries.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == ledgerEntryId && item.TreasuryAccountId == accountId,
                    token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<LedgerEntry>> ListPostedSdcLedgerEntriesAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<LedgerEntry>>(async (context, token) =>
        {
            var accountId = await GetSdcAccountIdAsync(context, token);
            var records = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId && item.Status == LedgerEntryStatus.Posted)
                .OrderByDescending(item => item.OccurredOn)
                .ThenByDescending(item => item.RecordedAtUtcUnixMs)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task AddClientLedgerEntryAsync(
        SdcClientLedgerEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var accountId = await GetSdcAccountIdAsync(context, token);
            if (entry.TreasuryAccountId != accountId)
                throw new InvalidOperationException("The client subledger accepts SDC entries only.");

            var partyExists = await context.Parties.AsNoTracking()
                .AnyAsync(item => item.Id == entry.PartyId, token);
            if (!partyExists)
                throw new KeyNotFoundException($"Party '{entry.PartyId}' does not exist.");

            var sourceRecord = await context.LedgerEntries.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == entry.SourceLedgerEntryId
                        && item.TreasuryAccountId == accountId,
                    token);
            if (sourceRecord is null)
                throw new KeyNotFoundException($"The source SDC ledger entry '{entry.SourceLedgerEntryId}' does not exist.");

            var source = FromRecord(sourceRecord);
            if (source.Status != LedgerEntryStatus.Posted)
                throw new InvalidOperationException("Only posted SDC movements can be distributed.");

            await ValidateFinancialContextAsync(context, entry, token);

            if (entry.EntryType == SdcClientLedgerEntryType.Correction)
            {
                await ValidateCorrectionAsync(context, entry, source, token);
            }
            else
            {
                var expectedDirection = entry.EntryType == SdcClientLedgerEntryType.Allocation
                    ? LedgerDirection.Receipt
                    : LedgerDirection.Disbursement;

                if (entry.Direction != expectedDirection || source.Direction != expectedDirection)
                    throw new InvalidOperationException("The client ledger event type does not match the source SDC movement direction.");

                var sourceEvents = await context.SdcClientLedgerEntries.AsNoTracking()
                    .Where(item => item.SourceLedgerEntryId == source.Id)
                    .ToListAsync(token);

                var distributedCentimes = sourceEvents.Aggregate(
                    0L,
                    (total, item) => checked(total + (
                        item.Direction == source.Direction
                            ? item.AmountCentimes
                            : -item.AmountCentimes)));

                var remainingCentimes = checked(source.Amount.Centimes - distributedCentimes);
                if (entry.Amount.Centimes > remainingCentimes)
                    throw new InvalidOperationException(
                        $"The requested amount exceeds the remaining undistributed source amount ({Money.FromCentimes(remainingCentimes)} DZD).");
            }

            context.SdcClientLedgerEntries.Add(ToRecord(entry));
            if (HasFinancialContext(entry))
                context.SdcClientLedgerContexts.Add(ToContextRecord(entry));

            if (entry.OfficeFileId is Guid fileId)
            {
                await EnsurePartyFileRoleAsync(context, entry.PartyId, fileId, PartyFileRoleType.Client, entry.RecordedAtUtc, token);
                if (entry.PromoterPartyId is Guid promoterId)
                    await EnsurePartyFileRoleAsync(context, promoterId, fileId, PartyFileRoleType.Promoter, entry.RecordedAtUtc, token);
                if (entry.RightsHolderPartyId is Guid rightsHolderId)
                    await EnsurePartyFileRoleAsync(context, rightsHolderId, fileId, PartyFileRoleType.RightsHolder, entry.RecordedAtUtc, token);
            }

            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task<SdcClientLedgerEntry?> GetClientLedgerEntryAsync(
        Guid entryId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.SdcClientLedgerEntries.AsNoTracking()
                .Include(item => item.Context)
                .SingleOrDefaultAsync(item => item.Id == entryId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<SdcClientLedgerEntry>> ListClientLedgerEntriesAsync(
        Guid partyId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<SdcClientLedgerEntry>>(async (context, token) =>
        {
            var records = await context.SdcClientLedgerEntries.AsNoTracking()
                .Include(item => item.Context)
                .Where(item => item.PartyId == partyId)
                .OrderBy(item => item.OccurredOn)
                .ThenBy(item => item.RecordedAtUtcUnixMs)
                .ThenBy(item => item.Id)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<SdcClientDistributionTotals> GetDistributionTotalsAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetSdcAccountIdAsync(context, token);
            var postedEntries = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId && item.Status == LedgerEntryStatus.Posted)
                .Select(item => new { item.Direction, item.AmountCentimes })
                .ToListAsync(token);

            var clientEntries = await context.SdcClientLedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .ToListAsync(token);

            var originals = clientEntries.ToDictionary(item => item.Id);
            long allocationCentimes = 0;
            long paymentCentimes = 0;
            long allocationCorrectionsCentimes = 0;
            long paymentCorrectionsCentimes = 0;

            foreach (var item in clientEntries)
            {
                switch (item.EntryType)
                {
                    case SdcClientLedgerEntryType.Allocation:
                        allocationCentimes = checked(allocationCentimes + item.AmountCentimes);
                        break;
                    case SdcClientLedgerEntryType.Payment:
                        paymentCentimes = checked(paymentCentimes + item.AmountCentimes);
                        break;
                    case SdcClientLedgerEntryType.Correction:
                        if (item.ReversesEntryId is not Guid originalId || !originals.TryGetValue(originalId, out var original))
                            throw new InvalidDataException("A client ledger correction refers to a missing original entry.");
                        if (original.EntryType == SdcClientLedgerEntryType.Allocation)
                            allocationCorrectionsCentimes = checked(allocationCorrectionsCentimes + item.AmountCentimes);
                        else if (original.EntryType == SdcClientLedgerEntryType.Payment)
                            paymentCorrectionsCentimes = checked(paymentCorrectionsCentimes + item.AmountCentimes);
                        else
                            throw new InvalidDataException("A client ledger correction cannot reverse another correction.");
                        break;
                    default:
                        throw new InvalidDataException("An unknown client ledger entry type was found.");
                }
            }

            var postedReceiptsCentimes = postedEntries
                .Where(item => item.Direction == LedgerDirection.Receipt)
                .Aggregate(0L, (total, item) => checked(total + item.AmountCentimes));
            var postedDisbursementsCentimes = postedEntries
                .Where(item => item.Direction == LedgerDirection.Disbursement)
                .Aggregate(0L, (total, item) => checked(total + item.AmountCentimes));
            var distributedReceiptsCentimes = checked(allocationCentimes - allocationCorrectionsCentimes);
            var distributedDisbursementsCentimes = checked(paymentCentimes - paymentCorrectionsCentimes);
            var unallocatedReceiptsCentimes = checked(postedReceiptsCentimes - distributedReceiptsCentimes);
            var unallocatedDisbursementsCentimes = checked(postedDisbursementsCentimes - distributedDisbursementsCentimes);

            if (unallocatedReceiptsCentimes < 0 || unallocatedDisbursementsCentimes < 0)
                throw new InvalidDataException("The distributed SDC total exceeds the posted treasury ledger.");

            return new SdcClientDistributionTotals(
                Money.FromCentimes(postedReceiptsCentimes),
                Money.FromCentimes(distributedReceiptsCentimes),
                Money.FromCentimes(unallocatedReceiptsCentimes),
                Money.FromCentimes(postedDisbursementsCentimes),
                Money.FromCentimes(distributedDisbursementsCentimes),
                Money.FromCentimes(unallocatedDisbursementsCentimes),
                Money.FromCentimes(checked(distributedReceiptsCentimes - distributedDisbursementsCentimes)));
        }, cancellationToken);

    private static bool HasFinancialContext(SdcClientLedgerEntry entry) =>
        entry.OfficeFileId is not null
        || entry.PromoterPartyId is not null
        || entry.RightsHolderPartyId is not null
        || entry.ProjectReference is not null
        || entry.PropertyUnitReference is not null;

    private static async Task ValidateFinancialContextAsync(
        OfficeDbContext context,
        SdcClientLedgerEntry entry,
        CancellationToken cancellationToken)
    {
        if (entry.OfficeFileId is Guid fileId
            && !await context.OfficeFiles.AsNoTracking().AnyAsync(file => file.Id == fileId, cancellationToken))
            throw new KeyNotFoundException($"Office file '{fileId}' does not exist.");

        if (entry.PromoterPartyId is Guid promoterId
            && !await context.Parties.AsNoTracking().AnyAsync(party => party.Id == promoterId, cancellationToken))
            throw new KeyNotFoundException($"Promoter party '{promoterId}' does not exist.");

        if (entry.RightsHolderPartyId is Guid rightsHolderId
            && !await context.Parties.AsNoTracking().AnyAsync(party => party.Id == rightsHolderId, cancellationToken))
            throw new KeyNotFoundException($"Rights-holder party '{rightsHolderId}' does not exist.");
    }

    private static async Task EnsurePartyFileRoleAsync(
        OfficeDbContext context,
        Guid partyId,
        Guid officeFileId,
        PartyFileRoleType role,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        var exists = await context.PartyFileRoles.AnyAsync(item =>
            item.PartyId == partyId
            && item.OfficeFileId == officeFileId
            && item.Role == role, cancellationToken);
        if (exists)
            return;

        context.PartyFileRoles.Add(new PartyFileRoleRecord
        {
            Id = Guid.NewGuid(),
            PartyId = partyId,
            OfficeFileId = officeFileId,
            Role = role,
            CreatedAtUtcUnixMs = createdAtUtc.ToUnixTimeMilliseconds()
        });
    }

    private static SdcClientLedgerContextRecord ToContextRecord(SdcClientLedgerEntry entry) => new()
    {
        LedgerEntryId = entry.Id,
        OfficeFileId = entry.OfficeFileId,
        PromoterPartyId = entry.PromoterPartyId,
        RightsHolderPartyId = entry.RightsHolderPartyId,
        ProjectReference = entry.ProjectReference,
        PropertyUnitReference = entry.PropertyUnitReference
    };

    private static async Task ValidateCorrectionAsync(
        OfficeDbContext context,
        SdcClientLedgerEntry entry,
        LedgerEntry source,
        CancellationToken cancellationToken)
    {
        if (entry.ReversesEntryId is not Guid originalId)
            throw new InvalidOperationException("A correction must identify the original client ledger entry.");

        var originalRecord = await context.SdcClientLedgerEntries.AsNoTracking()
            .Include(item => item.Context)
            .SingleOrDefaultAsync(
                item => item.Id == originalId
                    && item.PartyId == entry.PartyId
                    && item.SourceLedgerEntryId == source.Id,
                cancellationToken);
        if (originalRecord is null)
            throw new InvalidOperationException("The correction must refer to an entry for the same client and source SDC movement.");

        var original = FromRecord(originalRecord);
        if (original.EntryType == SdcClientLedgerEntryType.Correction)
            throw new InvalidOperationException("A correction cannot reverse another correction.");
        if (entry.Direction == original.Direction)
            throw new InvalidOperationException("A correction must reverse the original entry direction.");

        var alreadyReversedCentimes = await context.SdcClientLedgerEntries.AsNoTracking()
            .Where(item => item.ReversesEntryId == original.Id)
            .Select(item => item.AmountCentimes)
            .SumAsync(cancellationToken);
        var remainingCentimes = checked(original.Amount.Centimes - alreadyReversedCentimes);
        if (remainingCentimes <= 0 || entry.Amount.Centimes > remainingCentimes)
            throw new InvalidOperationException("The correction exceeds the amount remaining on the original client ledger entry.");

        var expectedSourceDirection = original.EntryType == SdcClientLedgerEntryType.Allocation
            ? LedgerDirection.Receipt
            : LedgerDirection.Disbursement;
        if (source.Direction != expectedSourceDirection || source.Status != LedgerEntryStatus.Posted)
            throw new InvalidOperationException("The original source SDC movement is no longer eligible for correction.");
    }

    private static async Task<Guid> GetSdcAccountIdAsync(
        OfficeDbContext context,
        CancellationToken cancellationToken)
    {
        var accountId = await context.TreasuryAccounts.AsNoTracking()
            .Where(account => account.Code == TreasuryAccountCode.SDC && account.IsActive)
            .Select(account => account.Id)
            .SingleOrDefaultAsync(cancellationToken);
        return accountId == Guid.Empty
            ? throw new InvalidOperationException("The SDC treasury account is missing or inactive.")
            : accountId;
    }

    private static PartyRecord ToRecord(Party party) => new()
    {
        Id = party.Id,
        DisplayName = party.DisplayName,
        PartyType = party.PartyType,
        Notes = party.Notes,
        CreatedAtUtcUnixMs = party.CreatedAtUtc.ToUnixTimeMilliseconds()
    };

    private static Party FromRecord(PartyRecord record) =>
        Party.Rehydrate(
            record.Id,
            record.DisplayName,
            record.PartyType,
            record.Notes,
            DateTimeOffset.FromUnixTimeMilliseconds(record.CreatedAtUtcUnixMs));

    private static SdcClientLedgerEntryRecord ToRecord(SdcClientLedgerEntry entry) => new()
    {
        Id = entry.Id,
        PartyId = entry.PartyId,
        TreasuryAccountId = entry.TreasuryAccountId,
        SourceLedgerEntryId = entry.SourceLedgerEntryId,
        EntryType = entry.EntryType,
        Direction = entry.Direction,
        AmountCentimes = entry.Amount.Centimes,
        OccurredOn = entry.OccurredOn,
        RecordedAtUtcUnixMs = entry.RecordedAtUtc.ToUnixTimeMilliseconds(),
        Reference = entry.Reference,
        Notes = entry.Notes,
        ReversesEntryId = entry.ReversesEntryId
    };

    private static SdcClientLedgerEntry FromRecord(SdcClientLedgerEntryRecord record) =>
        SdcClientLedgerEntry.Rehydrate(
            record.Id,
            record.PartyId,
            record.TreasuryAccountId,
            record.SourceLedgerEntryId,
            record.EntryType,
            record.Direction,
            Money.FromCentimes(record.AmountCentimes),
            record.OccurredOn,
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs),
            record.Reference,
            record.Notes,
            record.ReversesEntryId,
            record.Context?.OfficeFileId,
            record.Context?.PromoterPartyId,
            record.Context?.RightsHolderPartyId,
            record.Context?.ProjectReference,
            record.Context?.PropertyUnitReference);

    private static LedgerEntry FromRecord(LedgerEntryRecord record) =>
        LedgerEntry.Rehydrate(
            record.Id,
            record.TreasuryAccountId,
            record.Direction,
            Money.FromCentimes(record.AmountCentimes),
            record.OccurredOn,
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs),
            record.Reference,
            record.Notes,
            record.Status,
            record.EvidenceReference,
            record.PostedAtUtcUnixMs is long postedAt
                ? DateTimeOffset.FromUnixTimeMilliseconds(postedAt)
                : null);
}
