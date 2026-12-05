using NotaryPro.Application.Abstractions;

namespace NotaryPro.Application.Workspace;

public interface IPromoterPaymentChequeService
{
    Task<PromoterPaymentChequeSnapshot> IssueAsync(
        Guid batchId,
        string chequeNumber,
        DateOnly chequeDate,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentReportSnapshot> GetReportAsync(
        Guid batchId,
        CancellationToken cancellationToken = default);
}
