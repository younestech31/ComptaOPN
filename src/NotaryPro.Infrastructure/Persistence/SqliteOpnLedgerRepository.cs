using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Repository intentionally scoped to OPN. SDC entries cannot be read or
/// written through this surface, even though both accounts share one schema.
/// </summary>
public sealed class SqliteOpnLedgerRepository(SqliteOfficeDatabase database) : IOpnLedgerRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<Guid> GetAccountIdAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var account = await context.TreasuryAccounts.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Code == TreasuryAccountCode.OPN && item.IsActive, token);

            return account?.Id
                ?? throw new InvalidOperationException("The OPN treasury account is missing or inactive.");
        }, cancellationToken);

    public Task AddAsync(LedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return _database.WithContextAsync(async (context, token) =>
        {
            var opnAccountId = await GetOpnAccountIdAsync(context, token);
            if (entry.TreasuryAccountId != opnAccountId)
                throw new InvalidOperationException("The OPN ledger cannot accept an entry belonging to another treasury account.");
            if (entry.Status != LedgerEntryStatus.PendingEvidence)
                throw new InvalidOperationException("A new OPN ledger entry must await evidence before posting.");

            context.LedgerEntries.Add(ToRecord(entry));
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task UpdateAsync(LedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return _database.WithContextAsync(async (context, token) =>
        {
            var opnAccountId = await GetOpnAccountIdAsync(context, token);
            if (entry.TreasuryAccountId != opnAccountId)
                throw new InvalidOperationException("The OPN ledger cannot update an entry belonging to another treasury account.");
            if (entry.Status != LedgerEntryStatus.Posted)
                throw new InvalidOperationException("Only a posted OPN ledger entry can be saved by this operation.");

            var record = await context.LedgerEntries.SingleOrDefaultAsync(
                item => item.Id == entry.Id && item.TreasuryAccountId == opnAccountId, token);

            if (record is null)
                throw new KeyNotFoundException($"OPN ledger entry '{entry.Id}' does not exist.");
            if (record.Status != LedgerEntryStatus.PendingEvidence)
                throw new InvalidOperationException("A ledger entry can only be posted once.");

            record.Status = entry.Status;
            record.EvidenceReference = entry.EvidenceReference;
            record.PostedAtUtcUnixMs = entry.PostedAtUtc?.ToUnixTimeMilliseconds();
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<LedgerEntry?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var opnAccountId = await GetOpnAccountIdAsync(context, token);
            var record = await context.LedgerEntries.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == id && item.TreasuryAccountId == opnAccountId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<LedgerEntry>> ListRecentAsync(
        int take,
        CancellationToken cancellationToken = default)
    {
        if (take is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(take));

        return _database.WithContextAsync<IReadOnlyList<LedgerEntry>>(async (context, token) =>
        {
            var opnAccountId = await GetOpnAccountIdAsync(context, token);
            var records = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == opnAccountId)
                .OrderByDescending(item => item.OccurredOn)
                .ThenByDescending(item => item.RecordedAtUtcUnixMs)
                .Take(take)
                .ToListAsync(token);

            return records.Select(FromRecord).ToArray();
        }, cancellationToken);
    }

    public Task<Money> GetPostedBalanceAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var opnAccountId = await GetOpnAccountIdAsync(context, token);
            var signedCentimes = await context.LedgerEntries
                .Where(item => item.TreasuryAccountId == opnAccountId
                    && item.Status == LedgerEntryStatus.Posted)
                .Select(item => item.Direction == LedgerDirection.Receipt
                    ? item.AmountCentimes
                    : -item.AmountCentimes)
                .SumAsync(token);

            return Money.FromCentimes(signedCentimes);
        }, cancellationToken);

    private static Task<Guid> GetOpnAccountIdAsync(
        OfficeDbContext context,
        CancellationToken cancellationToken) =>
        context.TreasuryAccounts.AsNoTracking()
            .Where(item => item.Code == TreasuryAccountCode.OPN && item.IsActive)
            .Select(item => item.Id)
            .SingleOrDefaultAsync(cancellationToken)
            .ContinueWith(
                task => task.Result == Guid.Empty
                    ? throw new InvalidOperationException("The OPN treasury account is missing or inactive.")
                    : task.Result,
                cancellationToken,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

    private static LedgerEntryRecord ToRecord(LedgerEntry entry) => new()
    {
        Id = entry.Id,
        TreasuryAccountId = entry.TreasuryAccountId,
        Direction = entry.Direction,
        AmountCentimes = entry.Amount.Centimes,
        OccurredOn = entry.OccurredOn,
        RecordedAtUtcUnixMs = entry.RecordedAtUtc.ToUnixTimeMilliseconds(),
        Status = entry.Status,
        Reference = entry.Reference,
        EvidenceReference = entry.EvidenceReference,
        Notes = entry.Notes,
        PostedAtUtcUnixMs = entry.PostedAtUtc?.ToUnixTimeMilliseconds()
    };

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
