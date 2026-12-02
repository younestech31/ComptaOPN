using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Tests.Domain;

public sealed class CashMovementTests
{
    [Fact]
    public void Create_RecordsTheMovementWithoutAssumingSettlement()
    {
        var movement = CashMovement.Create(
            Guid.NewGuid(),
            MovementKind.Receipt,
            PaymentMethod.Cheque,
            FundPool.ThirdParty,
            Money.FromDinars(1000m),
            new DateOnly(2026, 12, 2),
            "CHECK-001",
            null,
            DateTimeOffset.UtcNow);

        Assert.Equal(Money.FromDinars(1000m), movement.Amount);
        Assert.Equal(PaymentMethod.Cheque, movement.PaymentMethod);
        Assert.Equal(FundPool.ThirdParty, movement.FundPool);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_RejectsNonPositiveAmounts(decimal dinars)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CashMovement.Create(
            Guid.NewGuid(),
            MovementKind.Receipt,
            PaymentMethod.Cash,
            FundPool.Office,
            Money.FromDinars(dinars),
            new DateOnly(2026, 12, 2),
            null,
            null,
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Create_RejectsUndefinedFundPool()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CashMovement.Create(
            Guid.NewGuid(),
            MovementKind.Receipt,
            PaymentMethod.Cash,
            (FundPool)99,
            Money.FromDinars(10m),
            new DateOnly(2026, 12, 2),
            null,
            null,
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Create_RequiresAnOfficeFile()
    {
        Assert.Throws<ArgumentException>(() => CashMovement.Create(
            Guid.Empty,
            MovementKind.Receipt,
            PaymentMethod.Cash,
            FundPool.Office,
            Money.FromDinars(10m),
            new DateOnly(2026, 12, 2),
            null,
            null,
            DateTimeOffset.UtcNow));
    }
}
