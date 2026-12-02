using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// A user-entered cash movement. Recording it does not mean it has been collected,
/// paid, approved, or posted to an accounting ledger.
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
        {
            throw new ArgumentException("An office file is required.", nameof(officeFileId));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        if (!Enum.IsDefined(paymentMethod))
        {
            throw new ArgumentOutOfRangeException(nameof(paymentMethod));
        }

        if (!Enum.IsDefined(fundPool))
        {
            throw new ArgumentOutOfRangeException(nameof(fundPool));
        }

        if (amount <= Money.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "The amount must be greater than zero.");
        }

        if (occurredOn == DateOnly.MinValue)
        {
            throw new ArgumentException("A valid movement date is required.", nameof(occurredOn));
        }

        var normalizedReference = NormalizeOptional(reference, nameof(reference), 120);
        var normalizedNotes = NormalizeOptional(notes, nameof(notes), 500);

        return new CashMovement(
            Guid.NewGuid(),
            officeFileId,
            kind,
            paymentMethod,
            fundPool,
            amount,
            occurredOn,
            normalizedReference,
            normalizedNotes,
            recordedAtUtc.ToUniversalTime());
    }

    private static string? NormalizeOptional(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();

        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        if (normalized.Length > maxLength)
        {
            throw new ArgumentOutOfRangeException(parameterName, $"Maximum length is {maxLength} characters.");
        }

        if (normalized.Any(char.IsControl))
        {
            throw new ArgumentException("Control characters are not allowed.", parameterName);
        }

        return normalized;
    }
}
