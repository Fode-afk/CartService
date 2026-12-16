using CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using migApp.Shared.Domain.ValueObjects;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.IntegrationEventHandlers.ProductSnapshot;

[Collection(DatabaseCollection.Name)]
public class AddProductSnapshotCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private async Task HandleAsync(AddProductSnapshotCommand command, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        await new AddProductSnapshotCommandHandler(context, Time).Handle(command, CancellationToken.None);
    }

    private async Task SeedSnapshotAsync(Domain.Snapshots.ProductSnapshot snapshot)
    {
        await using var context = Db.CreateContext();
        context.ProductSnapshots.Add(snapshot);
        await context.SaveChangesAsync();
    }

    private async Task<List<Domain.Snapshots.ProductSnapshot>> ReadAllAsync(Guid productId)
    {
        await using var context = Db.CreateContext();
        return await context.ProductSnapshots.IgnoreQueryFilters()
            .AsNoTracking().Where(p => p.ProductId == productId).ToListAsync();
    }

    private async Task<int> CountAllAsync()
    {
        await using var context = Db.CreateContext();
        return await context.ProductSnapshots.IgnoreQueryFilters().CountAsync();
    }

    [Fact]
    public async Task Handle_WhenSnapshotDoesNotExist_ShouldCreateItFromMessage()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var vendorId = Guid.NewGuid();

        // Act
        await HandleAsync(new(productId, vendorId, IsVisiblePublicly: true, Version: 3));

        // Assert
        var snapshot = (await ReadAllAsync(productId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.VendorId.Should().Be(vendorId);
        snapshot.IsVisiblePublicly.Should().BeTrue();
        snapshot.Version.Should().Be(3);
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.Markets.Should().BeEmpty(); 
        snapshot.IsDeleted.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_ShouldPreserveVisibilityFlag(bool visible)
    {
        // Arrange
        var productId = Guid.NewGuid();

        // Act
        await HandleAsync(new(productId, Guid.NewGuid(), visible, 1));

        // Assert
        (await ReadAllAsync(productId)).Single().IsVisiblePublicly.Should().Be(visible);
    }

    [Fact]
    public async Task Handle_ShouldNotTouchSnapshotsOfOtherProducts()
    {
        // Arrange
        var otherId = Guid.NewGuid();
        var other = new ProductSnapshotBuilder().WithProductId(otherId).WithMarkets(Market.DE).Build();
        await SeedSnapshotAsync(other);

        // Act
        await HandleAsync(new(Guid.NewGuid(), Guid.NewGuid(), true, 1));

        // Assert
        using var _ = new AssertionScope();
        (await CountAllAsync()).Should().Be(2);
        (await ReadAllAsync(otherId)).Single().Version.Should().Be(other.Version);
    }

    [Fact]
    public async Task Handle_ShouldNotCreateAnythingExceptProductSnapshot()
    {
        // Act
        await HandleAsync(new(Guid.NewGuid(), Guid.NewGuid(), true, 1));

        // Assert
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenSnapshotAlreadyExists_ShouldNotChangeIt()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var vendorId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).WithVendorId(vendorId).Visible(true).WithVersion(5)
            .WithMarkets(Market.DE).Build());
        var before = (await ReadAllAsync(productId)).Single();

        // Act
        await HandleAsync(new(productId, Guid.NewGuid(), IsVisiblePublicly: false, Version: 1));

        // Assert
        var after = (await ReadAllAsync(productId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        after.VendorId.Should().Be(vendorId);
        after.IsVisiblePublicly.Should().BeTrue();
        after.Version.Should().Be(before.Version);
        after.UpdatedAt.Should().Be(before.UpdatedAt);
        after.Markets.Should().Equal(Market.DE);
    }

    [Fact]
    public async Task Handle_WhenSnapshotExistsWithOlderVersion_ShouldNotOverwriteIt()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).WithVersion(2).Build());

        // Act
        await HandleAsync(new(productId, Guid.NewGuid(), false, Version: 10));

        // Assert
        (await ReadAllAsync(productId)).Single().Version.Should().Be(2);
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwice_ShouldCreateSingleSnapshot()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var command = new AddProductSnapshotCommand(productId, Guid.NewGuid(), true, 1);

        // Act
        await HandleAsync(command);
        Time.Advance(TimeSpan.FromMinutes(1));
        await HandleAsync(command);

        // Assert
        var snapshot = (await ReadAllAsync(productId)).Should().ContainSingle().Subject;
        snapshot.UpdatedAt.Should().Be(Now); 
    }

    [Fact]
    public async Task Handle_WhenTombstoneExists_ShouldNotThrowAndNotResurrectProduct()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(Domain.Snapshots.ProductSnapshot.CreateTombstone(productId, Now.AddMinutes(-5), version: 7));

        // Act
        var act = () => HandleAsync(new(productId, Guid.NewGuid(), IsVisiblePublicly: true, Version: 1));

        // Assert
        await act.Should().NotThrowAsync();
        var snapshot = (await ReadAllAsync(productId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.Version.Should().Be(7);
    }

    [Fact]
    public async Task Handle_WhenSnapshotWasDeletedAfterCreation_ShouldKeepItDeleted()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).Deleted().Build());

        // Act
        await HandleAsync(new(productId, Guid.NewGuid(), true, Version: 100));

        // Assert
        (await ReadAllAsync(productId)).Single().IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsCreatedConcurrently_ShouldCompleteSilentlyAndKeepWinner()
    {
        // Arrange
        var productId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(
            new(productId, Guid.NewGuid(), true, 1),
            new InsertConflictingProductSnapshotInterceptor(Db, productId));

        // Assert
        await act.Should().NotThrowAsync();
        (await ReadAllAsync(productId)).Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenSaveFailsAndSnapshotStillDoesNotExist_ShouldRethrowOriginalException()
    {
        // Arrange
        var productId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(new(productId, Guid.NewGuid(), true, 1), new ThrowOnSaveInterceptor());

        // Assert
        var ex = await act.Should().ThrowAsync<DbUpdateException>();
        ex.Which.Message.Should().Be("Simulated save failure");
        (await ReadAllAsync(productId)).Should().BeEmpty();
    }
}