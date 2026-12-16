using CartService.Application.Features.IntegrationEventHandlers.ProductVariantInventorySnapshot;
using CartService.Application.Interfaces.Metrics;
using CartService.Application.Messaging;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.IntegrationEventHandlers.ProductVariantInventorySnapshot;

[Collection(DatabaseCollection.Name)]
public class UpsertProductVariantInventorySnapshotCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private readonly IPublishEndpoint _publish = Substitute.For<IPublishEndpoint>();
    private readonly ICartMetrics _metrics = Substitute.For<ICartMetrics>();
    private readonly FakeLogger<UpsertProductVariantInventorySnapshotCommandHandler> _logger = new();

    private async Task HandleAsync(
        UpsertProductVariantInventorySnapshotCommand command, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        await new UpsertProductVariantInventorySnapshotCommandHandler(context, _publish, _metrics, _logger, Time)
            .Handle(command, CancellationToken.None);
    }

    private static UpsertProductVariantInventorySnapshotCommand Command(Guid variantId, int quantity, long version) =>
        new(variantId, quantity, version);

    private async Task<Guid> SeedAsync(int quantity = 10, long version = 5, bool deleted = false)
    {
        var variantId = Guid.NewGuid();
        var builder = new ProductVariantInventorySnapshotBuilder()
            .WithVariantId(variantId).WithQuantity(quantity).WithVersion(version);
        if (deleted)
            builder.Deleted();

        await using var context = Db.CreateContext();
        context.ProductVariantInventorySnapshots.Add(builder.Build());
        await context.SaveChangesAsync();
        return variantId;
    }

    private async Task<List<Domain.Snapshots.ProductVariantInventorySnapshot>> ReadAllAsync(Guid variantId)
    {
        await using var context = Db.CreateContext();
        return await context.ProductVariantInventorySnapshots.IgnoreQueryFilters()
            .AsNoTracking().Where(s => s.ProductVariantId == variantId).ToListAsync();
    }

    private async Task<Domain.Snapshots.ProductVariantInventorySnapshot> ReadAsync(Guid variantId) =>
        (await ReadAllAsync(variantId)).Single();

    private async Task<int> CountAllAsync()
    {
        await using var context = Db.CreateContext();
        return await context.ProductVariantInventorySnapshots.IgnoreQueryFilters().CountAsync();
    }

    private void AssertSuspendRequestedFor(Guid variantId) =>
        _publish.Received(1).Publish(
            Arg.Is<SuspendInventoryCartItemRequested>(m => m.ProductVariantId == variantId),
            Arg.Any<CancellationToken>());

    [Fact]
    public async Task Handle_WhenSnapshotDoesNotExist_ShouldCreateItFromMessage()
    {
        // Arrange
        var variantId = Guid.NewGuid();

        // Act
        await HandleAsync(Command(variantId, 7, 3));

        // Assert
        var snapshot = (await ReadAllAsync(variantId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.AvailableQuantity.Should().Be(Qty.Of(7));
        snapshot.InStock.Should().BeTrue();
        snapshot.Version.Should().Be(3);
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.IsDeleted.Should().BeFalse();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task Handle_WhenSnapshotDoesNotExist_ShouldStoreZeroAsOutOfStock(int quantity, bool inStock)
    {
        // Arrange
        var variantId = Guid.NewGuid();

        // Act
        await HandleAsync(Command(variantId, quantity, 1));

        // Assert
        (await ReadAsync(variantId)).InStock.Should().Be(inStock);
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsCreated_ShouldNotPublishOrRecordMetricsOrLog()
    {
        // Arrange
        await HandleAsync(Command(Guid.NewGuid(), 5, 1));

        // Assert
        using var _ = new AssertionScope();
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ShouldNotTouchOtherVariants()
    {
        // Arrange
        var otherId = await SeedAsync(quantity: 4, version: 5);

        // Act
        await HandleAsync(Command(Guid.NewGuid(), 9, 1));

        // Assert
        using var _ = new AssertionScope();
        (await CountAllAsync()).Should().Be(2);
        (await ReadAsync(otherId)).AvailableQuantity.Should().Be(Qty.Of(4));
    }

    [Theory]
    [InlineData(10, 3)] 
    [InlineData(3, 10)]
    [InlineData(5, 0)]
    [InlineData(0, 5)]
    public async Task Handle_WhenVersionIsNewer_ShouldApplyQuantityVersionAndTime(int before, int after)
    {
        // Arrange
        var variantId = await SeedAsync(before, version: 5);

        // Act
        await HandleAsync(Command(variantId, after, 6));

        // Assert
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.AvailableQuantity.Should().Be(Qty.Of(after));
        snapshot.Version.Should().Be(6);
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.InStock.Should().Be(after > 0);
    }

    [Theory]
    [InlineData(10, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 5)]
    [InlineData(0, 1)]
    public async Task Handle_WhenStockStatusChanges_ShouldPublishSuspendRequestOnceForThatVariant(int before, int after)
    {
        // Arrange
        var variantId = await SeedAsync(before, version: 5);

        // Act
        await HandleAsync(Command(variantId, after, 6));

        // Assert
        AssertSuspendRequestedFor(variantId);
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(10, 9)]
    [InlineData(3, 10)]
    [InlineData(0, 0)]
    public async Task Handle_WhenStockStatusIsTheSame_ShouldApplyDataButNotPublish(int before, int after)
    {
        // Arrange
        var variantId = await SeedAsync(before, version: 5);

        // Act
        await HandleAsync(Command(variantId, after, 6));

        // Assert
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.AvailableQuantity.Should().Be(Qty.Of(after));
        snapshot.Version.Should().Be(6);
        snapshot.UpdatedAt.Should().Be(Now);
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(5)]
    [InlineData(4)]
    [InlineData(0)]
    public async Task Handle_WhenVersionIsNotNewer_ShouldRecordOutdatedMetricAndChangeNothing(long version)
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);
        var before = await ReadAsync(variantId);

        // Act
        await HandleAsync(Command(variantId, 0, version));

        // Assert
        var after = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        after.AvailableQuantity.Should().Be(Qty.Of(10));
        after.Version.Should().Be(5);
        after.UpdatedAt.Should().Be(before.UpdatedAt);
        _metrics.Received(1).RecordSnapshotOutdated(nameof(UpsertProductVariantInventorySnapshotCommand));
        _publish.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenStockGoesToZeroAndBack_ShouldPublishOnEachTransitionOnly()
    {
        // Arrange
        var variantId = await SeedAsync(10, version: 5);

        // Act
        await HandleAsync(Command(variantId, 0, 6));
        await HandleAsync(Command(variantId, 0, 7));
        await HandleAsync(Command(variantId, 5, 8));

        // Assert
        await _publish.Received(2).Publish(
            Arg.Is<SuspendInventoryCartItemRequested>(m => m.ProductVariantId == variantId),
            Arg.Any<CancellationToken>());
        (await ReadAsync(variantId)).Version.Should().Be(8);
    }

    [Fact]
    public async Task Handle_WhenOutdatedMessageWouldChangeStockStatus_ShouldNotPublish()
    {
        // Arrange
        var variantId = await SeedAsync(10, version: 5);

        // Act
        await HandleAsync(Command(variantId, 0, 4));

        // Assert
        using var _ = new AssertionScope();
        _publish.ReceivedCalls().Should().BeEmpty();
        (await ReadAsync(variantId)).AvailableQuantity.Should().Be(Qty.Of(10));
    }

    [Fact]
    public async Task Handle_WhenSkippedMessageHidesTransition_ShouldPublishOnlyForCurrentDifference()
    {
        // Arrange
        var variantId = await SeedAsync(10, version: 5);

        // Act
        await HandleAsync(Command(variantId, 4, 9));

        // Assert
        _publish.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenMessagesArriveOutOfOrder_ShouldKeepNewestQuantity()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);

        // Act
        await HandleAsync(Command(variantId, 2, 8));
        await HandleAsync(Command(variantId, 6, 7));

        // Assert
        using var _ = new AssertionScope();
        (await ReadAsync(variantId)).AvailableQuantity.Should().Be(Qty.Of(2));
        _metrics.Received(1).RecordSnapshotOutdated(nameof(UpsertProductVariantInventorySnapshotCommand));
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwice_ShouldApplyAndPublishOnce()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var command = Command(variantId, 7, 3);

        // Act
        await HandleAsync(command);
        Time.Advance(TimeSpan.FromMinutes(1));
        await HandleAsync(command);

        // Assert
        using var _ = new AssertionScope();
        (await ReadAllAsync(variantId)).Should().ContainSingle().Which.UpdatedAt.Should().Be(Now);
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.Received(1).RecordSnapshotOutdated(nameof(UpsertProductVariantInventorySnapshotCommand));
    }

    [Fact]
    public async Task Handle_ShouldNotChangeCarts()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);
        var buyerId = Guid.NewGuid();
        var cart = new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid(), 2, variantId).Build();
        await SeedCartAsync(cart);

        await HandleAsync(Command(variantId, 0, 6));

        var stored = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        stored.Version.Should().Be(cart.Version);
        stored.Items.Single().IsAvailable.Should().BeTrue();
    }

    [Theory]
    [InlineData(100)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task Handle_WhenTombstoneExists_ShouldStaySilentAndChangeNothing(long version)
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var at = Now.AddMinutes(-5);
        await using (var seed = Db.CreateContext())
        {
            seed.ProductVariantInventorySnapshots.Add(
                Domain.Snapshots.ProductVariantInventorySnapshot.CreateTombstone(variantId, at, version: 7));
            await seed.SaveChangesAsync();
        }

        // Act
        var act = () => HandleAsync(Command(variantId, 50, version));

        // Assert
        await act.Should().NotThrowAsync();
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        snapshot.Version.Should().Be(7);
        snapshot.UpdatedAt.Should().Be(at);
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenRegularSnapshotWasDeleted_ShouldStaySilentAndNotResurrectStock()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5, deleted: true);
        var before = await ReadAsync(variantId);

        // Act
        await HandleAsync(Command(variantId, 50, before.Version + 10));

        // Assert
        var after = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        after.AvailableQuantity.Should().Be(Qty.Zero);
        after.Version.Should().Be(before.Version);
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public async Task Handle_WhenQuantityIsNegativeAndSnapshotDoesNotExist_ShouldLogWarningAndCreateNothing(int quantity)
    {
        // Arrange
        var variantId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(Command(variantId, quantity, 1));

        // Assert
        await act.Should().NotThrowAsync();
        using var _ = new AssertionScope();
        (await ReadAllAsync(variantId)).Should().BeEmpty();
        _logger.Collector.GetSnapshot().Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenQuantityIsNegativeAndSnapshotExists_ShouldKeepItIntact()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);
        var before = await ReadAsync(variantId);

        // Act
        var act = () => HandleAsync(Command(variantId, -5, 6));

        // Assert
        await act.Should().NotThrowAsync();
        var after = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        after.AvailableQuantity.Should().Be(Qty.Of(10));
        after.Version.Should().Be(before.Version);
        _publish.ReceivedCalls().Should().BeEmpty();
        _logger.Collector.GetSnapshot().Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsCreatedConcurrently_ShouldThrowAndApplyNewerDataOnRedelivery()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var command = Command(variantId, 10, 2);
        var winner = new InsertConflictingInventorySnapshotInterceptor(Db, variantId, quantity: 0, version: 1);

        // Act
        var first = () => HandleAsync(command, winner);

        // Assert
        await first.Should().ThrowAsync<DbUpdateException>();
        (await ReadAsync(variantId)).AvailableQuantity.Should().Be(Qty.Zero);
        _publish.ReceivedCalls().Should().BeEmpty(); 

        await HandleAsync(command);

        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.AvailableQuantity.Should().Be(Qty.Of(10));
        snapshot.Version.Should().Be(2);
        AssertSuspendRequestedFor(variantId);
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsCreatedConcurrentlyWithNewerVersion_ShouldKeepWinnerOnRedelivery()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var command = Command(variantId, 10, 2);
        await FluentActions.Awaiting(() => HandleAsync(
                command, new InsertConflictingInventorySnapshotInterceptor(Db, variantId, 3, version: 9)))
            .Should().ThrowAsync<DbUpdateException>();

        // Act
        await HandleAsync(command);

        // Assert
        (await ReadAsync(variantId)).AvailableQuantity.Should().Be(Qty.Of(3));
        _metrics.Received(1).RecordSnapshotOutdated(nameof(UpsertProductVariantInventorySnapshotCommand));
    }

    [Fact]
    public async Task Handle_WhenSaveFailsOnCreate_ShouldPropagateAndCreateNothing()
    {
        // Arrange
        var variantId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(Command(variantId, 5, 1), new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        (await ReadAllAsync(variantId)).Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSaveFailsOnUpdate_ShouldPropagateAndKeepSnapshotIntact()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);
        
        // Act
        var act = () => HandleAsync(Command(variantId, 0, 6), new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.AvailableQuantity.Should().Be(Qty.Of(10));
        snapshot.Version.Should().Be(5);
        AssertSuspendRequestedFor(variantId);
    }

    [Fact]
    public async Task Handle_WhenPublishFails_ShouldPropagateAndNotApplyUpdate()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);
        _publish.Publish(Arg.Any<SuspendInventoryCartItemRequested>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("broker down")));

        // Act
        var act = () => HandleAsync(Command(variantId, 0, 6));

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        (await ReadAsync(variantId)).AvailableQuantity.Should().Be(Qty.Of(10));
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsChangedConcurrently_ShouldThrowConcurrencyExceptionAndApplyOnRedelivery()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);
        var competitor = new RunOnceBeforeSaveInterceptor(async () =>
        {
            await using var other = Db.CreateContext();
            var s = await other.ProductVariantInventorySnapshots.SingleAsync(x => x.ProductVariantId == variantId);
            s.TryApply(Qty.Of(4), Now, version: 6);
            await other.SaveChangesAsync();
        });

        // Act
        var first = () => HandleAsync(Command(variantId, 1, 7), competitor);

        // Assert
        await first.Should().ThrowAsync<DbUpdateConcurrencyException>();

        await HandleAsync(Command(variantId, 1, 7));
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.AvailableQuantity.Should().Be(Qty.Of(1));
        snapshot.Version.Should().Be(7);
    }
}