using CartService.Application.Features.IntegrationEventHandlers.ProductVariantSnapshot;
using CartService.Application.Interfaces.Metrics;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.IntegrationEventHandlers.ProductVariantSnapshot;

[Collection(DatabaseCollection.Name)]
public class DeleteProductVariantSnapshotCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private readonly ICartMetrics _metrics = Substitute.For<ICartMetrics>();

    private async Task HandleAsync(DeleteProductVariantSnapshotCommand command, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        await new DeleteProductVariantSnapshotCommandHandler(context, _metrics, Time)
            .Handle(command, CancellationToken.None);
    }

    private static DeleteProductVariantSnapshotCommand Command(Guid variantId, long version) => new(variantId, version);

    private async Task SeedSnapshotAsync(Domain.Snapshots.ProductVariantSnapshot snapshot)
    {
        await using var context = Db.CreateContext();
        context.ProductVariantSnapshots.Add(snapshot);
        await context.SaveChangesAsync();
    }

    private async Task<Guid> SeedAsync(Guid? productId = null, long version = 5)
    {
        var variantId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductVariantSnapshotBuilder()
            .WithVariantId(variantId).WithProductId(productId ?? Guid.NewGuid()).WithVersion(version).Build());
        return variantId;
    }

    private async Task<List<Domain.Snapshots.ProductVariantSnapshot>> ReadAllAsync(Guid variantId)
    {
        await using var context = Db.CreateContext();
        return await context.ProductVariantSnapshots.IgnoreQueryFilters()
            .AsNoTracking().Where(v => v.ProductVariantId == variantId).ToListAsync();
    }

    private async Task<Domain.Snapshots.ProductVariantSnapshot> ReadAsync(Guid variantId) => (await ReadAllAsync(variantId)).Single();

    [Fact]
    public async Task Handle_WhenVersionIsNewer_ShouldMarkDeletedAndApplyVersionAndTime()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var variantId = await SeedAsync(productId, version: 5);

        // Act
        await HandleAsync(Command(variantId, 6));

        // Assert
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.DeletedAt.Should().Be(Now);
        snapshot.Version.Should().Be(6);
        snapshot.ProductId.Should().Be(productId);
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ShouldNotTouchOtherVariantsOfSameProduct()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var variantId = await SeedAsync(productId);
        var siblingId = await SeedAsync(productId);

        // Act
        await HandleAsync(Command(variantId, 6));

        // Assert
        var sibling = await ReadAsync(siblingId);
        using var _ = new AssertionScope();
        sibling.IsDeleted.Should().BeFalse();
        sibling.Version.Should().Be(5);
    }

    [Fact]
    public async Task Handle_ShouldNotChangeCarts()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var variantId = await SeedAsync(productId);
        var buyerId = Guid.NewGuid();
        var cart = new CartBuilder().WithBuyerId(buyerId).WithItem(productId, 2, variantId).Build();
        await SeedCartAsync(cart);

        // Act
        await HandleAsync(Command(variantId, 6));

        // Assert
        var stored = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        stored.Version.Should().Be(cart.Version);
        stored.Items.Single().IsAvailable.Should().BeTrue();
    }

    [Theory]
    [InlineData(5)]
    [InlineData(4)]
    [InlineData(0)]
    public async Task Handle_WhenVersionIsNotNewerThanLiveSnapshot_ShouldRecordOutdatedMetricAndChangeNothing(long version)
    {
        // Arrange
        var variantId = await SeedAsync(version: 5);

        // Act
        await HandleAsync(Command(variantId, version));

        // Assert
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeFalse();
        snapshot.Version.Should().Be(5);
        _metrics.Received(1).RecordSnapshotOutdated(nameof(DeleteProductVariantSnapshotCommand));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(7)]
    [InlineData(3)]
    public async Task Handle_WhenTombstoneAlreadyExists_ShouldChangeNothingAndStaySilent(long version)
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var at = Now.AddMinutes(-5);
        await SeedSnapshotAsync(Domain.Snapshots.ProductVariantSnapshot.CreateTombstone(variantId, at, version: 7));

        // Act
        await HandleAsync(Command(variantId, version));

        // Assert
        var snapshot = (await ReadAllAsync(variantId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.Version.Should().Be(7);
        snapshot.DeletedAt.Should().Be(at);
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenRegularSnapshotWasDeletedEarlier_ShouldChangeNothingAndStaySilent()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var at = Now.AddMinutes(-5);
        await SeedSnapshotAsync(new ProductVariantSnapshotBuilder().WithVariantId(variantId).DeletedAt(at).Build());
        var before = await ReadAsync(variantId);

        // Act
        await HandleAsync(Command(variantId, before.Version + 5));

        // Assert
        var after = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        after.DeletedAt.Should().Be(at);
        after.Version.Should().Be(before.Version);
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwice_ShouldDeleteOnceWithoutOutdatedMetric()
    {
        // Arrange
        var variantId = await SeedAsync();
        var command = Command(variantId, 6);
        
        // Act
        await HandleAsync(command);
        Time.Advance(TimeSpan.FromMinutes(1));
        await HandleAsync(command);

        // Assert
        using var _ = new AssertionScope();
        (await ReadAsync(variantId)).DeletedAt.Should().Be(Now); 
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSnapshotDoesNotExist_ShouldCreateTombstoneWithMessageVersion()
    {
        // Arrange
        var variantId = Guid.NewGuid();

        // Act
        await HandleAsync(Command(variantId, 7));

        // Assert
        var snapshot = (await ReadAllAsync(variantId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.DeletedAt.Should().Be(Now);
        snapshot.Version.Should().Be(7);
        snapshot.ProductId.Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenTombstoneIsCreated_ShouldBlockLaterAddVariantSnapshot()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await HandleAsync(Command(variantId, 7));

        // Act
        await using var context = Db.CreateContext();
        await new AddProductVariantSnapshotCommandHandler(context)
            .Handle(new AddProductVariantSnapshotCommand(variantId, Guid.NewGuid(), 1), CancellationToken.None);

        // Assert
        (await ReadAllAsync(variantId)).Should().ContainSingle().Which.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsCreatedConcurrentlyBeforeTombstone_ShouldThrowAndDeleteOnRedelivery()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var command = Command(variantId, 7);
        var winner = new InsertConflictingVariantSnapshotInterceptor(Db, variantId, Guid.NewGuid(), version: 1);

        // Act
        var first = () => HandleAsync(command, winner);

        // Assert
        await first.Should().ThrowAsync<DbUpdateException>();
        (await ReadAsync(variantId)).IsDeleted.Should().BeFalse();

        await HandleAsync(command); 

        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.Version.Should().Be(7);
    }

    [Fact]
    public async Task Handle_WhenConcurrentWinnerHasNewerVersionThanDelete_ShouldRecordOutdatedOnRedelivery()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var command = Command(variantId, 7);
        await FluentActions.Awaiting(() => HandleAsync(
                command, new InsertConflictingVariantSnapshotInterceptor(Db, variantId, Guid.NewGuid(), version: 9)))
            .Should().ThrowAsync<DbUpdateException>();

        // Act
        await HandleAsync(command);

        // Assert
        using var _ = new AssertionScope();
        (await ReadAsync(variantId)).IsDeleted.Should().BeFalse();
        _metrics.Received(1).RecordSnapshotOutdated(nameof(DeleteProductVariantSnapshotCommand));
    }

    [Fact]
    public async Task Handle_WhenSaveFailsOnDelete_ShouldPropagateAndKeepSnapshotIntact()
    {
        // Arrange
        var variantId = await SeedAsync(version: 5);

        // Act
        var act = () => HandleAsync(Command(variantId, 6), new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeFalse();
        snapshot.Version.Should().Be(5);
    }

    [Fact]
    public async Task Handle_WhenSaveFailsOnTombstone_ShouldPropagateAndCreateNothing()
    {
        // Arrange
        var variantId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(Command(variantId, 7), new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        (await ReadAllAsync(variantId)).Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsDeletedConcurrently_ShouldThrowConcurrencyExceptionAndStaySilentOnRedelivery()
    {
        // Arrange
        var variantId = await SeedAsync(version: 5);
        var competitorAt = Now.AddMinutes(-1);
        var competitor = new RunOnceBeforeSaveInterceptor(async () =>
        {
            await using var other = Db.CreateContext();
            var s = await other.ProductVariantSnapshots.SingleAsync(x => x.ProductVariantId == variantId);
            s.TryMarkDeleted(competitorAt, version: 6);
            await other.SaveChangesAsync();
        });

        // Act
        var first = () => HandleAsync(Command(variantId, 7), competitor);

        // Assert
        await first.Should().ThrowAsync<DbUpdateConcurrencyException>();

        await HandleAsync(Command(variantId, 7));
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.DeletedAt.Should().Be(competitorAt);
        snapshot.Version.Should().Be(6);
        _metrics.ReceivedCalls().Should().BeEmpty();
    }
}