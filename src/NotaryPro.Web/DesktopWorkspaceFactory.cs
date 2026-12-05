using NotaryPro.Application.Workspace;
using NotaryPro.Desktop.ViewModels;
using NotaryPro.Infrastructure.Clock;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Web;

internal static class DesktopWorkspaceFactory
{
    internal static MainWindowViewModel Create(SqliteOfficeDatabase database)
    {
        var clock = new SystemClock();
        var files = new SqliteOfficeFileRepository(database);
        var workspace = new OfficeWorkspaceService(files, new SqliteCashMovementRepository(database), clock);
        var parties = new OfficePartyService(files, new SqliteOfficePartyRepository(database), clock);
        var deposits = new SqliteOfficeDepositRepository(database);
        var tax = new SqliteTaxVerificationRepository(database);
        var eligibility = new PromoterPaymentEligibilityService(new SqlitePromoterPaymentEligibilityRepository(database));
        var batches = new PromoterPaymentBatchService(eligibility, new SqlitePromoterPaymentBatchRepository(database));
        var cheques = new PromoterPaymentChequeService(batches, new SqlitePromoterPaymentChequeRepository(database));
        return new MainWindowViewModel(
            workspace,
            parties,
            new OpnLedgerService(new SqliteOpnLedgerRepository(database), clock),
            new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock),
            new TreasuryReconciliationService(new SqliteTreasuryReconciliationRepository(database), clock),
            new SdcClientSubledgerService(new SqliteSdcClientSubledgerRepository(database), clock),
            new PartyFileRoleService(new SqlitePartyFileRoleRepository(database), clock),
            new IncomingLoanChequeService(new SqliteIncomingLoanChequeRepository(database), clock),
            new OfficeDepositService(deposits, clock),
            new TaxVerificationService(deposits, tax, clock),
            new DepositSettlementService(deposits, tax, new SqliteDepositSettlementRepository(database), clock),
            eligibility, batches, cheques, new PortableWorkspacePlatform());
    }
}
