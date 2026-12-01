using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Exceptions;
using NotaryPro.Application.Workspace;
using NotaryPro.Application.Workspace.Requests;
using NotaryPro.Domain.Treasury;
using NotaryPro.Infrastructure.InMemory;

namespace NotaryPro.Domain.Tests.Application;

public sealed class OfficeWorkspaceServiceTests
{
    [Fact]
    public async Task CreateFile_RejectsDuplicateReferencesIgnoringCase()
    {
        var service = CreateService();
        var request = new CreateOfficeFileRequest(
            "CASE-001",
            "ملف تجريبي",
            new DateOnly(2026, 12, 2));

        await service.CreateFileAsync(request);

        await Assert.ThrowsAsync<DuplicateOfficeFileReferenceException>(
            () => service.CreateFileAsync(request with { Reference = "case-001" }));
    }

    [Fact]
    public async Task RegisterMovement_RequiresAnExistingFile()
    {
        var service = CreateService();

        await Assert.ThrowsAsync<OfficeFileNotFoundException>(() =>
            service.RegisterMovementAsync(
                new RegisterCashMovementRequest(
                    Guid.NewGuid(),
                    MovementKind.Receipt,
                    PaymentMethod.Cash,
                    100m,
                    new DateOnly(2026, 12, 2),
                    null,
                    null)));
    }

    [Fact]
    public async Task RegisterMovement_StoresTheAmountAsCentimes()
    {
        var service = CreateService();
        var file = await service.CreateFileAsync(
            new CreateOfficeFileRequest(
                "CASE-002",
                "ملف تجريبي",
                new DateOnly(2026, 12, 2)));

        var movement = await service.RegisterMovementAsync(
            new RegisterCashMovementRequest(
                file.Id,
                MovementKind.Expense,
                PaymentMethod.Cash,
                1250.50m,
                new DateOnly(2026, 12, 2),
                "DOC-001",
                null));

        Assert.Equal(125050, movement.Amount.Centimes);
        Assert.False(movement.IsSettlementConfirmed);
    }

    private static IOfficeWorkspaceService CreateService()
    {
        var clock = new FixedClock(DateTimeOffset.Parse("2026-12-02T12:00:00Z"));
        return new OfficeWorkspaceService(
            new InMemoryOfficeFileRepository(),
            new InMemoryCashMovementRepository(),
            clock);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
