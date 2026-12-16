using CartService.Application.Features.IntegrationEventHandlers.ProductVariantSnapshot;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.IntegrationEventHandlers.ProductVariantSnapshot;

[Collection(DatabaseCollection.Name)]
public class AddProductVariantSnapshotCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private async Task HandleAsync(AddProductVariantSnapshotCommand command, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        await new AddProductVariantSnapshotCommandHandler(context).Handle(command, CancellationToken.None);
    }

    private async Task SeedSnapshotAsync(Domain.Snapshots.ProductVariantSnapshot snapshot)
    {
        await using var context = Db.CreateContext();
        context.ProductVariantSnapshots.Add(snapshot);
        await context.SaveChangesAsync();
    }

    private async Task<List<Domain.Snapshots.ProductVariantSnapshot>> ReadAllAsync(Guid variantId)
    {
        await using var context = Db.CreateContext();
        return await context.ProductVariantSnapshots.IgnoreQueryFilters()
            .AsNoTracking().Where(v => v.ProductVariantId == variantId).ToListAsync();
    }

    private async Task<int> CountAllAsync()
    {
        await using var context = Db.CreateContext();
        return await context.ProductVariantSnapshots.IgnoreQueryFilters().CountAsync();
    }

    [Fact]
    public async Task Handle_WhenSnapshotDoesNotExist_ShouldCreateItFromMessage()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();

        // Act
        await HandleAsync(new(variantId, productId, Version: 3));

        // Assert
        var snapshot = (await ReadAllAsync(variantId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.ProductId.Should().Be(productId);
        snapshot.Version.Should().Be(3);
        snapshot.IsDeleted.Should().BeFalse();
        snapshot.DeletedAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ShouldNotTouchOtherVariantsOrCarts()
    {
        // Arrange
        var otherId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductVariantSnapshotBuilder().WithVariantId(otherId).WithVersion(5).Build());

        // Act
        await HandleAsync(new(Guid.NewGuid(), Guid.NewGuid(), 1));

        // Assert
        using var _ = new AssertionScope();
        (await CountAllAsync()).Should().Be(2);
        (await ReadAllAsync(otherId)).Single().Version.Should().Be(5);
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenSeveralVariantsOfSameProduct_ShouldCreateEachSeparately()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        // Act
        await HandleAsync(new(first, productId, 1));
        await HandleAsync(new(second, productId, 1));

        // Assert
        using var _ = new AssertionScope();
        (await ReadAllAsync(first)).Single().ProductId.Should().Be(productId);
        (await ReadAllAsync(second)).Single().ProductId.Should().Be(productId);
    }

    [Fact]
    public async Task Handle_WhenSnapshotAlreadyExists_ShouldNotChangeIt()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductVariantSnapshotBuilder()
            .WithVariantId(variantId).WithProductId(productId).WithVersion(5).Build());

        // Act
        await HandleAsync(new(variantId, Guid.NewGuid(), Version: 99));

        // Assert
        var snapshot = (await ReadAllAsync(variantId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.ProductId.Should().Be(productId);
        snapshot.Version.Should().Be(5);
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwice_ShouldCreateSingleSnapshot()
    {
        // Arrange
        var command = new AddProductVariantSnapshotCommand(Guid.NewGuid(), Guid.NewGuid(), 1);

        // Act
        await HandleAsync(command);
        await HandleAsync(command);

        // Assert
        (await CountAllAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Handle_WhenTombstoneExists_ShouldNotThrowAndNotResurrectVariant()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var at = Now.AddMinutes(-5);
        await SeedSnapshotAsync(Domain.Snapshots.ProductVariantSnapshot.CreateTombstone(variantId, at, version: 7));

        // Act
        var act = () => HandleAsync(new(variantId, Guid.NewGuid(), Version: 1));

        // Assert
        await act.Should().NotThrowAsync();
        var snapshot = (await ReadAllAsync(variantId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.ProductId.Should().BeEmpty();
        snapshot.Version.Should().Be(7);
    }

    [Fact]
    public async Task Handle_WhenRegularSnapshotWasDeleted_ShouldKeepItDeleted()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var deletedAt = Now.AddMinutes(-5);
        await SeedSnapshotAsync(new ProductVariantSnapshotBuilder()
            .WithVariantId(variantId).DeletedAt(deletedAt).Build());

        // Act
        await HandleAsync(new(variantId, Guid.NewGuid(), Version: 100));

        // Assert
        var snapshot = (await ReadAllAsync(variantId)).Single();
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.DeletedAt.Should().Be(deletedAt);
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsCreatedConcurrently_ShouldCompleteSilentlyAndKeepWinner()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(
            new(variantId, productId, 1),
            new InsertConflictingVariantSnapshotInterceptor(Db, variantId, productId));

        // Assert
        await act.Should().NotThrowAsync();
        (await ReadAllAsync(variantId)).Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenTombstoneIsCreatedConcurrently_ShouldCompleteSilentlyAndKeepDeleted()
    {
        // Arrange
        var variantId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(
            new(variantId, Guid.NewGuid(), 1),
            new InsertConflictingVariantTombstoneInterceptor(Db, variantId));

        // Assert
        await act.Should().NotThrowAsync();
        (await ReadAllAsync(variantId)).Should().ContainSingle().Which.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenSaveFailsAndSnapshotStillDoesNotExist_ShouldRethrowOriginalException()
    {
        // Arrange
        var variantId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(new(variantId, Guid.NewGuid(), 1), new ThrowOnSaveInterceptor());

        // Assert
        var ex = await act.Should().ThrowAsync<DbUpdateException>();
        ex.Which.Message.Should().Be("Simulated save failure");
        (await ReadAllAsync(variantId)).Should().BeEmpty();
    }
}