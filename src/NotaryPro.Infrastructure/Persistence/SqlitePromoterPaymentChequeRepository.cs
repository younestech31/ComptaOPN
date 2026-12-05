using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqlitePromoterPaymentChequeRepository(
    SqliteOfficeDatabase database) : IPromoterPaymentChequeRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<PromoterPaymentChequeSnapshot> IssueAsync(
        Guid batchId,
        string chequeNumber,
        DateOnly chequeDate,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var batch = await context.PromoterPaymentBatches
                .Include(item => item.PromoterParty)
                .Include(item => item.TreasuryAccount)
                .Include(item => item.Lines)
                .SingleOrDefaultAsync(item => item.Id == batchId, token)
                ?? throw new KeyNotFoundException("The promoter batch does not exist.");

            if (batch.Status != PromoterPaymentBatchStatus.Approved
                || batch.ApprovedAtUtcUnixMs is null)
                throw new InvalidOperationException("A cheque can only be issued for an approved promoter batch.");

            var included = batch.Lines
                .Where(item => item.Decision == PromoterPaymentBatchLineDecision.Included)
                .ToArray();
            var lineTotal = included.Aggregate(
                0L, (sum, item) => checked(sum + item.ProposedAmountCentimes));
            if (included.Length == 0 || lineTotal <= 0 || lineTotal != batch.TotalAmountCentimes)
                throw new InvalidDataException("The approved batch total does not match its included lines.");

            if (batch.TreasuryAccount is null
                || batch.TreasuryAccount.Code != TreasuryAccountCode.SDC
                || !batch.TreasuryAccount.IsActive)
                throw new InvalidOperationException("The promoter cheque must be drawn on the active SDC treasury account.");

            if (batch.PromoterParty is null)
                throw new InvalidDataException("The approved batch promoter party is missing.");

            var existing = await context.PromoterPaymentCheques.AsNoTracking()
                .AnyAsync(item => item.BatchId == batchId, token);
            if (existing)
                throw new InvalidOperationException("A cheque has already been issued for this approved batch.");

            var numberInUse = await context.PromoterPaymentCheques.AsNoTracking()
                .AnyAsync(item => item.TreasuryAccountId == batch.TreasuryAccountId
                    && item.ChequeNumber == chequeNumber, token);
            if (numberInUse)
                throw new InvalidOperationException("This cheque number is already registered for the SDC account.");

            var record = new PromoterPaymentChequeRecord
            {
                Id = Guid.NewGuid(),
                BatchId = batch.Id,
                TreasuryAccountId = batch.TreasuryAccountId,
                PayeePartyId = batch.PromoterPartyId,
                ChequeNumber = chequeNumber,
                ChequeDate = chequeDate,
                AmountCentimes = batch.TotalAmountCentimes,
                IssuedAtUtcUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            context.PromoterPaymentCheques.Add(record);
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);

            return new PromoterPaymentChequeSnapshot(
                record.Id,
                record.BatchId,
                record.TreasuryAccountId,
                batch.TreasuryAccount.Code.ToString(),
                record.PayeePartyId,
                batch.PromoterParty.DisplayName,
                record.ChequeNumber,
                record.ChequeDate,
                record.AmountCentimes,
                DateTimeOffset.FromUnixTimeMilliseconds(record.IssuedAtUtcUnixMs));
        }, cancellationToken);

    public Task<PromoterPaymentChequeSnapshot?> GetByBatchIdAsync(
        Guid batchId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.PromoterPaymentCheques.AsNoTracking()
                .Include(item => item.TreasuryAccount)
                .Include(item => item.PayeeParty)
                .SingleOrDefaultAsync(item => item.BatchId == batchId, token);
            if (record is null)
                return null;

            return new PromoterPaymentChequeSnapshot(
                record.Id,
                record.BatchId,
                record.TreasuryAccountId,
                record.TreasuryAccount?.Code.ToString() ?? "SDC",
                record.PayeePartyId,
                record.PayeeParty?.DisplayName ?? string.Empty,
                record.ChequeNumber,
                record.ChequeDate,
                record.AmountCentimes,
                DateTimeOffset.FromUnixTimeMilliseconds(record.IssuedAtUtcUnixMs));
        }, cancellationToken);
}
