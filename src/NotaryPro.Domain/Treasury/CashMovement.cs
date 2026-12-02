using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// A user-entered movement. Registration is not proof of collection or payment.
/// Settlement can only be confirmed or rejected explicitly, with a recorded reference/reason.
/// </summary>
public sealed class CashMovement
{
    private CashMovement(
        Guid id,
        Guid officeFileId,
        MovementKind kind,
        PaymentMethod paymentMethod,
        FundPool fundPool,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? notes,
        DateTimeOffset recordedAtUtc)
    {
        Id = id;
        OfficeFileId = officeFileId;
        Kind = kind;
        PaymentMethod = paymentMethod;
        FundPool = fundPool;
        Amount = amount;
        OccurredOn = occurredOn;
        Reference = reference;
        Notes = notes;
        RecordedAtUtc = recordedAtUtc;
        SettlementStatus = MovementSettlementStatus.Pending;
    }

    public Guid Id { get; }
    public Guid OfficeFileId { get; }
    public MovementKind Kind { get; }
    public PaymentMethod PaymentMethod { get; }
    public FundPool FundPool { get; }
    public Money Amount { get; }
    public DateOnly OccurredOn { get; }
    public string? Reference { get; }
    public string? Notes { get; }
    public DateTimeOffset RecordedAtUtc { get; }
    public MovementSettlementStatus SettlementStatus { get; private set; }
    public string? SettlementNote { get; private set; }
    public DateTimeOffset? SettledAtUtc { get; private set; }

    public static CashMovement Create(
        Guid officeFileId,
        MovementKind kind,
        PaymentMethod paymentMethod,
        FundPool fundPool,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? notes,
        DateTimeOffset recordedAtUtc)
    {
        if (officeFileId == Guid.Empty)
            throw new ArgumentException("An office file is required.", nameof(officeFileId));
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
        if (!Enum.IsDefined(paymentMethod))
            throw new ArgumentOutOfRangeException(nameof(paymentMethod));
        if (!Enum.IsDefined(fundPool))
            throw new ArgumentOutOfRangeException(nameof(fundPool));
        if (amount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(amount), "The amount must be greater than zero.");
        if (occurredOn == DateOnly.MinValue)
            throw new ArgumentException("A valid movement date is required.", nameof(occurredOn));

        return new CashMovement(
            Guid.NewGuid(),
            officeFileId,
            kind,
            paymentMethod,
            fundPool,
            amount,
            occurredOn,
            NormalizeOptional(reference, nameof(reference), 120),
            NormalizeOptional(notes, nameof(notes), 500),
            recordedAtUtc.ToUniversalTime());
    }

    public void ConfirmSettlement(string evidenceReference, DateTimeOffset confirmedAtUtc)
    {
        EnsurePending();
        EnsureValidTimestamp(confirmedAtUtc, nameof(confirmedAtUtc));
        var normalizedReference = NormalizeRequired(evidenceReference, nameof(evidenceReference), 160);
        SettlementNote = normalizedReference;
        SettlementStatus = MovementSettlementStatus.Confirmed;
        SettledAtUtc = confirmedAtUtc.ToUniversalTime();
    }

    public void RejectSettlement(string reason, DateTimeOffset rejectedAtUtc)
    {
        EnsurePending();
        EnsureValidTimestamp(rejectedAtUtc, nameof(rejectedAtUtc));
        var normalizedReason = NormalizeRequired(reason, nameof(reason), 300);
        SettlementNote = normalizedReason;
        SettlementStatus = MovementSettlementStatus.Rejected;
        SettledAtUtc = rejectedAtUtc.ToUniversalTime();
    }

    private void EnsurePending()
    {
        if (SettlementStatus != MovementSettlementStatus.Pending)
            throw new InvalidOperationException("Only a pending movement can change settlement status.");
    }

    private static void EnsureValidTimestamp(DateTimeOffset value, string parameterName)
    {
        if (value == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid timestamp is required.", parameterName);
    }

    private static string NormalizeRequired(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
            throw new ArgumentException("A value is required.", parameterName);
        if (normalized.Length > maxLength)
            throw new ArgumentOutOfRangeException(parameterName, $"Maximum length is {maxLength} characters.");
        if (normalized.Any(char.IsControl))
            throw new ArgumentException("Control characters are not allowed.", parameterName);
        return normalized;
    }

    private static string? NormalizeOptional(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
            return null;
        if (normalized.Length > maxLength)
            throw new ArgumentOutOfRangeException(parameterName, $"Maximum length is {maxLength} characters.");
        if (normalized.Any(char.IsControl))
            throw new ArgumentException("Control characters are not allowed.", parameterName);
        return normalized;
    }
}
