using System.Globalization;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Web;

// Transport adapter only: all registration, posting and persistence stay in the existing services.
public sealed class WebLedger(OpnLedgerService opn, SdcLedgerService sdc)
{
    public async Task<object> ReadAsync(string account, CancellationToken token)
    {
        ValidateAccount(account);
        var entries = account == "OPN"
            ? await opn.ListRecentAsync(500, token)
            : await sdc.ListRecentAsync(500, token);
        var balance = account == "OPN"
            ? await opn.GetPostedBalanceAsync(token)
            : await sdc.GetPostedBalanceAsync(token);
        return new
        {
            Account = account,
            BalanceCentimes = balance.Centimes.ToString(CultureInfo.InvariantCulture),
            Entries = entries.Select(ToResponse).ToArray(),
            Limit = 500
        };
    }

    public async Task<object> RegisterAsync(string account, RegisterLedgerRequest request, CancellationToken token)
    {
        ValidateAccount(account);
        // String input avoids converting money through JavaScript floating-point numbers.
        var text = request.AmountInDinars?.Trim();
        if (text is null || !System.Text.RegularExpressions.Regex.IsMatch(text, @"^[0-9]{1,14}(\.[0-9]{1,2})?$"))
            throw new ArgumentException("Enter a positive amount with at most two decimal places (decimal separator: dot).");
        var amount = Money.FromDinars(decimal.Parse(text, CultureInfo.InvariantCulture));
        var entry = account == "OPN"
            ? await opn.RegisterPendingAsync(request.Direction, amount, request.OccurredOn, request.Reference, request.Notes, token)
            : await sdc.RegisterPendingAsync(request.Direction, amount, request.OccurredOn, request.Reference, request.Notes, token);
        return ToResponse(entry);
    }

    public async Task<object> PostAsync(string account, Guid id, PostLedgerRequest request, CancellationToken token)
    {
        ValidateAccount(account);
        var entry = account == "OPN"
            ? await opn.PostAsync(id, request.EvidenceReference ?? string.Empty, token)
            : await sdc.PostAsync(id, request.EvidenceReference ?? string.Empty, token);
        return ToResponse(entry);
    }

    private static void ValidateAccount(string account)
    {
        if (account is not ("OPN" or "SDC")) throw new ArgumentException("Unknown treasury account. Use OPN or SDC.");
    }

    private static object ToResponse(LedgerEntry entry) => new
    {
        entry.Id, entry.TreasuryAccountId, entry.Direction,
        AmountCentimes = entry.Amount.Centimes.ToString(CultureInfo.InvariantCulture),
        entry.OccurredOn, entry.RecordedAtUtc, entry.Reference, entry.Notes,
        entry.Status, entry.EvidenceReference, entry.PostedAtUtc
    };
}

public sealed record RegisterLedgerRequest(LedgerDirection Direction, string? AmountInDinars,
    DateOnly OccurredOn, string? Reference, string? Notes);
public sealed record PostLedgerRequest(string? EvidenceReference);
public sealed record UnlockRequest(string? Passphrase, string? SetupToken);
