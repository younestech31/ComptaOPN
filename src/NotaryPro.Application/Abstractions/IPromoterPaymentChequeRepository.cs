namespace NotaryPro.Application.Abstractions;

public interface IPromoterPaymentChequeRepository
{
    Task<PromoterPaymentChequeSnapshot> IssueAsync(
        Guid batchId,
        string chequeNumber,
        DateOnly chequeDate,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentChequeSnapshot?> GetByBatchIdAsync(
        Guid batchId,
        CancellationToken cancellationToken = default);
}
