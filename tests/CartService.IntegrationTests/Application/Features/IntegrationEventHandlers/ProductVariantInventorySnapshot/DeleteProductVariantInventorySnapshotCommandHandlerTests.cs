using CartService.Application.Features.IntegrationEventHandlers.ProductVariantInventorySnapshot;
using CartService.Application.Interfaces.Metrics;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.IntegrationEventHandlers.ProductVariantInventorySnapshot;

[Collection(DatabaseCollection.Name)]
public class DeleteProductVariantInventorySnapshotCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private readonly ICartMetrics _metrics = Substitute.For<ICartMetrics>();

    private async Task HandleAsync(
        DeleteProductVariantInventorySnapshotCommand command, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        await new DeleteProductVariantInventorySnapshotCommandHandler(context, _metrics, Time)
            .Handle(command, CancellationToken.None);
    }

    private static DeleteProductVariantInventorySnapshotCommand Command(Guid variantId, long version) =>
        new(variantId, version);

    private async Task<Guid> SeedAsync(int quantity = 10, long version = 5, bool deleted = false)
    {
        var variantId = Guid.NewGuid();
        var builder = new ProductVariantInventorySnapshotBuilder()
            .WithVariantId(variantId).WithQuantity(quantity).WithVersion(version);
        if (deleted)
            builder.Deleted();

        await SeedSnapshotAsync(builder.Build());
        return variantId;
    }

    private async Task SeedSnapshotAsync(Domain.Snapshots.ProductVariantInventorySnapshot snapshot)
    {
        await using var context = Db.CreateContext();
        context.ProductVariantInventorySnapshots.Add(snapshot);
        await context.SaveChangesAsync();
    }

    private async Task<List<Domain.Snapshots.ProductVariantInventorySnapshot>> ReadAllAsync(Guid variantId)
    {
        await using var context = Db.CreateContext();
        return await context.ProductVariantInventorySnapshots.IgnoreQueryFilters()
            .AsNoTracking().Where(s => s.ProductVariantId == variantId).ToListAsync();
    }

    private async Task<Domain.Snapshots.ProductVariantInventorySnapshot> ReadAsync(Guid variantId) =>
        (await ReadAllAsync(variantId)).Single();

    [Fact]
    public async Task Handle_WhenVersionIsNewer_ShouldMarkDeletedResetQuantityAndApplyVersionAndTime()
    {
        // Arrange
        var variantId = await SeedAsync(quantity: 10, version: 5);

        // Act
        await HandleAsync(Command(variantId, 6));

        // Assert
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        snapshot.InStock.Should().BeFalse();
        snapshot.Version.Should().Be(6);
        snapshot.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsDeleted_ShouldNotRecordMetrics()
    {
        // Arrange
        var variantId = await SeedAsync();

        // Act
        await HandleAsync(Command(variantId, 6));

        // Assert
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ShouldNotTouchOtherVariants()
    {
        // Arrange
        var variantId = await SeedAsync(quantity: 10, version: 5);
        var otherId = await SeedAsync(quantity: 4, version: 5);

        // Act
        await HandleAsync(Command(variantId, 6));

        // Assert
        var other = await ReadAsync(otherId);
        using var _ = new AssertionScope();
        other.IsDeleted.Should().BeFalse();
        other.AvailableQuantity.Should().Be(Qty.Of(4));
        other.Version.Should().Be(5);
    }

    [Fact]
    public async Task Handle_ShouldNotChangeCarts()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);
        var buyerId = Guid.NewGuid();
        var cart = new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid(), 2, variantId).Build();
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
    public async Task Handle_WhenVersionIsNotNewerThanLiveSnapshot_ShouldRecordOutdatedMetricAndChangeNothing(
        long version)
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);
        var before = await ReadAsync(variantId);

        // Act
        await HandleAsync(Command(variantId, version));

        // Assert
        var after = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        after.IsDeleted.Should().BeFalse();
        after.AvailableQuantity.Should().Be(Qty.Of(10));
        after.Version.Should().Be(5);
        after.UpdatedAt.Should().Be(before.UpdatedAt);
        _metrics.Received(1).RecordSnapshotOutdated(nameof(DeleteProductVariantInventorySnapshotCommand));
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
        await SeedSnapshotAsync(Domain.Snapshots.ProductVariantInventorySnapshot.CreateTombstone(variantId, at, version: 7));

        // Act
        await HandleAsync(Command(variantId, version));

        // Assert
        var snapshot = (await ReadAllAsync(variantId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.Version.Should().Be(7);
        snapshot.UpdatedAt.Should().Be(at);
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenRegularSnapshotWasDeletedEarlier_ShouldChangeNothingAndStaySilent()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5, deleted: true);
        var before = await ReadAsync(variantId);

        // Act
        await HandleAsync(Command(variantId, before.Version + 5));

        // Assert
        var after = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        after.Version.Should().Be(before.Version);
        after.UpdatedAt.Should().Be(before.UpdatedAt);
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwice_ShouldDeleteOnceWithoutOutdatedMetric()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);
        var command = Command(variantId, 6);

        // Act
        await HandleAsync(command);
        Time.Advance(TimeSpan.FromMinutes(1));
        await HandleAsync(command);

        // Assert
        using var _ = new AssertionScope();
        (await ReadAsync(variantId)).UpdatedAt.Should().Be(Now);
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
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        snapshot.InStock.Should().BeFalse();
        snapshot.Version.Should().Be(7);
        snapshot.UpdatedAt.Should().Be(Now);
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenTombstoneIsCreated_ShouldBlockLaterUpsert()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await HandleAsync(Command(variantId, 7));
        var publish = Substitute.For<IPublishEndpoint>();

        // Act
        await using var context = Db.CreateContext();
        await new UpsertProductVariantInventorySnapshotCommandHandler(
                context, publish, _metrics,
                new FakeLogger<UpsertProductVariantInventorySnapshotCommandHandler>(), Time)
            .Handle(new UpsertProductVariantInventorySnapshotCommand(variantId, 50, 100), CancellationToken.None);

        // Assert
        var snapshot = (await ReadAllAsync(variantId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        publish.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsCreatedConcurrentlyBeforeTombstone_ShouldThrowAndDeleteOnRedelivery()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var command = Command(variantId, 7);
        var winner = new InsertConflictingInventorySnapshotInterceptor(Db, variantId, quantity: 5, version: 1);

        // Act
        var first = () => HandleAsync(command, winner);

        // Assert
        await first.Should().ThrowAsync<DbUpdateException>();
        (await ReadAsync(variantId)).IsDeleted.Should().BeFalse();

        await HandleAsync(command);

        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        snapshot.Version.Should().Be(7);
    }

    [Fact]
    public async Task Handle_WhenConcurrentWinnerHasNewerVersionThanDelete_ShouldRecordOutdatedOnRedelivery()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var command = Command(variantId, 7);
        await FluentActions.Awaiting(() => HandleAsync(
                command, new InsertConflictingInventorySnapshotInterceptor(Db, variantId, 5, version: 9)))
            .Should().ThrowAsync<DbUpdateException>();

        // Act
        await HandleAsync(command);

        // Assert
        using var _ = new AssertionScope();
        (await ReadAsync(variantId)).IsDeleted.Should().BeFalse();
        _metrics.Received(1).RecordSnapshotOutdated(nameof(DeleteProductVariantInventorySnapshotCommand));
    }

    [Fact]
    public async Task Handle_WhenSaveFailsOnDelete_ShouldPropagateAndKeepSnapshotIntact()
    {
        // Arrange
        var variantId = await SeedAsync(10, 5);

        // Act
        var act = () => HandleAsync(Command(variantId, 6), new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeFalse();
        snapshot.AvailableQuantity.Should().Be(Qty.Of(10));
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
    public async Task Handle_WhenSnapshotIsChangedConcurrently_ShouldThrowConcurrencyExceptionAndDeleteOnRedelivery()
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
        var first = () => HandleAsync(Command(variantId, 7), competitor);

        // Assert
        await first.Should().ThrowAsync<DbUpdateConcurrencyException>();

        await HandleAsync(Command(variantId, 7));
        var snapshot = await ReadAsync(variantId);
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.Version.Should().Be(7);
    }
}