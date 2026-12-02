using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// Immutable release event for all or part of an allocation hold.
/// </summary>
public sealed class SdcAllocationHoldRelease
{
    private SdcAllocationHoldRelease(
        Guid id,
        Guid holdId,
        Money amount,
        string reason,
        DateTimeOffset releasedAtUtc)
    {
        Id = id;
        HoldId = holdId;
        Amount = amount;
        Reason = reason;
        ReleasedAtUtc = releasedAtUtc;
    }

    public Guid Id { get; }
    public Guid HoldId { get; }
    public Money Amount { get; }
    public string Reason { get; }
    public DateTimeOffset ReleasedAtUtc { get; }

    public static SdcAllocationHoldRelease Create(
        SdcAllocationHold hold,
        Money amount,
        string reason,
        DateTimeOffset releasedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(hold);
        if (amount <= Money.Zero || amount > hold.Amount)
            throw new ArgumentOutOfRangeException(nameof(amount), "The released amount must be positive and cannot exceed the original hold.");
        if (releasedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid release timestamp is required.", nameof(releasedAtUtc));

        var normalizedReason = reason?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedReason)
            || normalizedReason.Length > 300
            || normalizedReason.Any(char.IsControl))
            throw new ArgumentException("A release reason of at most 300 characters is required.", nameof(reason));

        return new SdcAllocationHoldRelease(
            Guid.NewGuid(), hold.Id, amount, normalizedReason, releasedAtUtc.ToUniversalTime());
    }

    public static SdcAllocationHoldRelease Rehydrate(
        Guid id,
        Guid holdId,
        Money amount,
        string reason,
        DateTimeOffset releasedAtUtc)
    {
        if (id == Guid.Empty || holdId == Guid.Empty)
            throw new ArgumentException("Valid release and hold identifiers are required.");
        var dummyHold = SdcAllocationHold.Rehydrate(
            holdId, Guid.NewGuid(), Guid.NewGuid(), amount, reason, releasedAtUtc);
        var validated = Create(dummyHold, amount, reason, releasedAtUtc);
        return new SdcAllocationHoldRelease(id, holdId, validated.Amount, validated.Reason, validated.ReleasedAtUtc);
    }
}
