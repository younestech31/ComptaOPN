using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Workspace;

public sealed record DepositSettlementChequeSnapshot(
    DepositSettlementCheque Cheque,
    DepositSettlementChequeStatus Status,
    string? CurrentChequeNumber,
    DateOnly? CurrentChequeDate,
    string? LastEvidenceReference,
    string? LastNotes);

public sealed record DepositSettlementSnapshot(
    DepositSettlement Settlement,
    IReadOnlyList<DepositSettlementChequeSnapshot> Cheques);
