using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// Immutable client subledger event backed by a posted SDC movement.
/// Allocations credit a client, payments debit a client, and corrections
/// reverse part of a prior allocation/payment without deleting history.
/// </summary>
public sealed class SdcClientLedgerEntry
{
    private SdcClientLedgerEntry(
        Guid id,
        Guid partyId,
        Guid treasuryAccountId,
        Guid sourceLedgerEntryId,
        SdcClientLedgerEntryType entryType,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        DateTimeOffset recordedAtUtc,
        string? reference,
        string? notes,
        Guid? reversesEntryId)
    {
        Id = id;
        PartyId = partyId;
        TreasuryAccountId = treasuryAccountId;
        SourceLedgerEntryId = sourceLedgerEntryId;
        EntryType = entryType;
        Direction = direction;
        Amount = amount;
        OccurredOn = occurredOn;
        RecordedAtUtc = recordedAtUtc;
        Reference = reference;
        Notes = notes;
        ReversesEntryId = reversesEntryId;
    }

    public Guid Id { get; }
    public Guid PartyId { get; }
    public Guid TreasuryAccountId { get; }
    public Guid SourceLedgerEntryId { get; }
    public SdcClientLedgerEntryType EntryType { get; }
    public LedgerDirection Direction { get; }
    public Money Amount { get; }
    public DateOnly OccurredOn { get; }
    public DateTimeOffset RecordedAtUtc { get; }
    public string? Reference { get; }
    public string? Notes { get; }
    public Guid? ReversesEntryId { get; }

    public static SdcClientLedgerEntry CreateAllocation(
        Guid partyId,
        Guid sdcAccountId,
        LedgerEntry source,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? notes,
        DateTimeOffset recordedAtUtc)
    {
        ValidateSource(partyId, sdcAccountId, source, LedgerDirection.Receipt, amount, occurredOn, recordedAtUtc);
        return new SdcClientLedgerEntry(
            Guid.NewGuid(), partyId, sdcAccountId, source.Id,
            SdcClientLedgerEntryType.Allocation, LedgerDirection.Receipt,
            amount, occurredOn, recordedAtUtc.ToUniversalTime(),
            NormalizeOptional(reference, nameof(reference), 120),
            NormalizeOptional(notes, nameof(notes), 500), null);
    }

    public static SdcClientLedgerEntry CreatePayment(
        Guid partyId,
        Guid sdcAccountId,
        LedgerEntry source,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? notes,
        DateTimeOffset recordedAtUtc)
    {
        ValidateSource(partyId, sdcAccountId, source, LedgerDirection.Disbursement, amount, occurredOn, recordedAtUtc);
        return new SdcClientLedgerEntry(
            Guid.NewGuid(), partyId, sdcAccountId, source.Id,
            SdcClientLedgerEntryType.Payment, LedgerDirection.Disbursement,
            amount, occurredOn, recordedAtUtc.ToUniversalTime(),
            NormalizeOptional(reference, nameof(reference), 120),
            NormalizeOptional(notes, nameof(notes), 500), null);
    }

    public static SdcClientLedgerEntry CreateCorrection(
        SdcClientLedgerEntry original,
        Money amount,
        DateOnly occurredOn,
        string reason,
        DateTimeOffset recordedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.EntryType == SdcClientLedgerEntryType.Correction)
            throw new InvalidOperationException("A correction must reverse an allocation or payment, not another correction.");
        if (amount <= Money.Zero || amount > original.Amount)
            throw new ArgumentOutOfRangeException(nameof(amount), "The correction amount must be positive and cannot exceed the original entry.");
        if (occurredOn == DateOnly.MinValue)
            throw new ArgumentException("A valid correction date is required.", nameof(occurredOn));
        if (recordedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid recording timestamp is required.", nameof(recordedAtUtc));

        var normalizedReason = NormalizeRequired(reason, nameof(reason), 300);
        return new SdcClientLedgerEntry(
            Guid.NewGuid(), original.PartyId, original.TreasuryAccountId,
            original.SourceLedgerEntryId, SdcClientLedgerEntryType.Correction,
            original.Direction == LedgerDirection.Receipt
                ? LedgerDirection.Disbursement
                : LedgerDirection.Receipt,
            amount, occurredOn, recordedAtUtc.ToUniversalTime(),
            null, normalizedReason, original.Id);
    }

    public static SdcClientLedgerEntry Rehydrate(
        Guid id,
        Guid partyId,
        Guid treasuryAccountId,
        Guid sourceLedgerEntryId,
        SdcClientLedgerEntryType entryType,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        DateTimeOffset recordedAtUtc,
        string? reference,
        string? notes,
        Guid? reversesEntryId)
    {
        if (id == Guid.Empty || partyId == Guid.Empty || treasuryAccountId == Guid.Empty || sourceLedgerEntryId == Guid.Empty)
            throw new ArgumentException("Valid entry, party, account, and source ledger identifiers are required.");
        if (!Enum.IsDefined(entryType) || !Enum.IsDefined(direction))
            throw new ArgumentOutOfRangeException(nameof(entryType));
        if (amount <= Money.Zero || occurredOn == DateOnly.MinValue || recordedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A positive amount and valid dates are required.");

        if (entryType == SdcClientLedgerEntryType.Allocation
            && (direction != LedgerDirection.Receipt || reversesEntryId is not null))
            throw new ArgumentException("An allocation must be a receipt and cannot reverse another entry.");
        if (entryType == SdcClientLedgerEntryType.Payment
            && (direction != LedgerDirection.Disbursement || reversesEntryId is not null))
            throw new ArgumentException("A payment must be a disbursement and cannot reverse another entry.");
        if (entryType == SdcClientLedgerEntryType.Correction
            && (reversesEntryId is null || reversesEntryId == Guid.Empty || string.IsNullOrWhiteSpace(notes)))
            throw new ArgumentException("A correction requires an original entry and a reason.");

        return new SdcClientLedgerEntry(
            id, partyId, treasuryAccountId, sourceLedgerEntryId,
            entryType, direction, amount, occurredOn, recordedAtUtc.ToUniversalTime(),
            NormalizeOptional(reference, nameof(reference), 120),
            NormalizeOptional(notes, nameof(notes), 500),
            reversesEntryId);
    }

    private static void ValidateSource(
        Guid partyId,
        Guid sdcAccountId,
        LedgerEntry source,
        LedgerDirection expectedDirection,
        Money amount,
        DateOnly occurredOn,
        DateTimeOffset recordedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (partyId == Guid.Empty || sdcAccountId == Guid.Empty)
            throw new ArgumentException("A party and SDC account are required.");
        if (source.TreasuryAccountId != sdcAccountId)
            throw new InvalidOperationException("The source movement does not belong to the SDC account.");
        if (source.Status != LedgerEntryStatus.Posted)
            throw new InvalidOperationException("Only posted SDC movements can be distributed.");
        if (source.Direction != expectedDirection)
            throw new InvalidOperationException($"The source SDC movement must be a {expectedDirection}.");
        if (amount <= Money.Zero || amount > source.Amount)
            throw new ArgumentOutOfRangeException(nameof(amount), "The distributed amount must be positive and cannot exceed the source movement.");
        if (occurredOn == DateOnly.MinValue || recordedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("Valid dates are required.");
    }

    private static string NormalizeRequired(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > maxLength || normalized.Any(char.IsControl))
            throw new ArgumentException($"A non-empty value of at most {maxLength} characters is required.", parameterName);
        return normalized;
    }

    private static string? NormalizeOptional(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
            return null;
        if (normalized.Length > maxLength || normalized.Any(char.IsControl))
            throw new ArgumentException($"Maximum length is {maxLength} characters and control characters are not allowed.", parameterName);
        return normalized;
    }
}
