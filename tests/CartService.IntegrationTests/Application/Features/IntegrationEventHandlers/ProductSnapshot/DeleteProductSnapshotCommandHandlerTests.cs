using CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot;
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
using migApp.Shared.Domain.ValueObjects;
using NSubstitute;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.IntegrationEventHandlers.ProductSnapshot;

[Collection(DatabaseCollection.Name)]
public class DeleteProductSnapshotCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private readonly IPublishEndpoint _publish = Substitute.For<IPublishEndpoint>();
    private readonly ICartMetrics _metrics = Substitute.For<ICartMetrics>();

    private async Task HandleAsync(DeleteProductSnapshotCommand command, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        await new DeleteProductSnapshotCommandHandler(context, _publish, _metrics, Time)
            .Handle(command, CancellationToken.None);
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

    private void AssertSuspendRequestedFor(Guid productId) =>
        _publish.Received(1).Publish(
            Arg.Is<SuspendProductCartItemsRequested>(m => m.ProductId == productId),
            Arg.Any<CancellationToken>());

    [Fact]
    public async Task Handle_WhenVersionIsNewer_ShouldMarkSnapshotDeletedAndInvisible()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var vendorId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).WithVendorId(vendorId).Visible(true).WithVersion(5).Build());

        // Act
        await HandleAsync(new(productId, Version: 6));

        // Assert
        var snapshot = (await ReadAllAsync(productId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.Version.Should().Be(6);
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.VendorId.Should().Be(vendorId);
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsDeleted_ShouldKeepMarkets()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).WithMarkets(Market.DE, Market.BY).Build());
        var version = (await ReadAllAsync(productId)).Single().Version;

        // Act
        await HandleAsync(new(productId, version + 1));

        // Assert
        (await ReadAllAsync(productId)).Single().Markets.Should().BeEquivalentTo([Market.DE, Market.BY]);
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsDeleted_ShouldPublishSuspendRequestForThatProductOnly()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).WithVersion(5).Build());

        // Act
        await HandleAsync(new(productId, 6));

        // Assert
        AssertSuspendRequestedFor(productId);
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ShouldNotTouchSnapshotsOfOtherProducts()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).WithVersion(5).Build());
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(otherId).WithVersion(5).Build());

        // Act
        await HandleAsync(new(productId, 6));

        // Assert
        var other = (await ReadAllAsync(otherId)).Single();
        using var _ = new AssertionScope();
        other.IsDeleted.Should().BeFalse();
        other.Version.Should().Be(5);
    }

    [Fact]
    public async Task Handle_ShouldNotChangeCarts()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var buyerId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).WithVersion(5).Build());
        var cart = new CartBuilder().WithBuyerId(buyerId).WithItem(productId, 2).Build();
        await SeedCartAsync(cart);

        // Act
        await HandleAsync(new(productId, 6));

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
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(true).WithVersion(5).Build());
        var before = (await ReadAllAsync(productId)).Single();

        // Act
        await HandleAsync(new(productId, version));

        // Assert
        var after = (await ReadAllAsync(productId)).Single();
        using var _ = new AssertionScope();
        after.IsDeleted.Should().BeFalse();
        after.IsVisiblePublicly.Should().BeTrue();
        after.Version.Should().Be(before.Version);
        after.UpdatedAt.Should().Be(before.UpdatedAt);
        _metrics.Received(1).RecordSnapshotOutdated(nameof(DeleteProductSnapshotCommand));
        _publish.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwice_ShouldDeleteAndPublishOnce()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).WithVersion(5).Build());
        var command = new DeleteProductSnapshotCommand(productId, 6);

        // Act
        await HandleAsync(command);
        Time.Advance(TimeSpan.FromMinutes(1));
        await HandleAsync(command);

        // Assert
        var snapshot = (await ReadAllAsync(productId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.UpdatedAt.Should().Be(Now);
        AssertSuspendRequestedFor(productId);
        _metrics.DidNotReceive().RecordSnapshotOutdated(Arg.Any<string>());
    }

    [Theory]
    [InlineData(8)]
    [InlineData(7)]
    [InlineData(3)] 
    public async Task Handle_WhenSnapshotIsAlreadyDeleted_ShouldChangeNothingAndStaySilent(long version)
    {
        // Arrange
        var productId = Guid.NewGuid();
        var at = Now.AddMinutes(-5);
        await SeedSnapshotAsync(Domain.Snapshots.ProductSnapshot.CreateTombstone(productId, at, version: 7));

        // Act
        await HandleAsync(new(productId, version));

        // Assert
        var snapshot = (await ReadAllAsync(productId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.Version.Should().Be(7);
        snapshot.UpdatedAt.Should().Be(at);
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty(); 
    }

    [Fact]
    public async Task Handle_WhenRegularSnapshotWasDeletedEarlier_ShouldChangeNothingAndStaySilent()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).Deleted().Build());
        var before = (await ReadAllAsync(productId)).Single();

        // Act
        await HandleAsync(new(productId, before.Version + 5));

        // Assert
        var after = (await ReadAllAsync(productId)).Single();
        using var _ = new AssertionScope();
        after.Version.Should().Be(before.Version);
        after.UpdatedAt.Should().Be(before.UpdatedAt);
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSnapshotDoesNotExist_ShouldCreateTombstoneWithMessageVersion()
    {
        // Arrange
        var productId = Guid.NewGuid();

        // Act
        await HandleAsync(new(productId, Version: 7));

        // Assert
        var snapshot = (await ReadAllAsync(productId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.Version.Should().Be(7);
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.VendorId.Should().BeEmpty();
        snapshot.Markets.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSnapshotDoesNotExist_ShouldNotPublishOrRecordMetric()
    {
        // Arrange
        await HandleAsync(new(Guid.NewGuid(), 7));

        // Assert
        using var _ = new AssertionScope();
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenTombstoneIsCreated_ShouldBlockLaterAddProductSnapshot()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await HandleAsync(new(productId, 7));

        // Act
        await using var context = Db.CreateContext();
        await new AddProductSnapshotCommandHandler(context, Time)
            .Handle(new AddProductSnapshotCommand(productId, Guid.NewGuid(), true, 1), CancellationToken.None);

        // Assert
        var snapshot = (await ReadAllAsync(productId)).Should().ContainSingle().Subject;
        snapshot.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsCreatedConcurrentlyBeforeTombstone_ShouldThrowAndDeleteOnRedelivery()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var command = new DeleteProductSnapshotCommand(productId, Version: 7);

        // Act
        var first = () => HandleAsync(command, new InsertConflictingProductSnapshotInterceptor(Db, productId));

        // Assert
        await first.Should().ThrowAsync<DbUpdateException>();
        (await ReadAllAsync(productId)).Single().IsDeleted.Should().BeFalse();

        await HandleAsync(command);

        var snapshot = (await ReadAllAsync(productId)).Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.Version.Should().Be(7);
        AssertSuspendRequestedFor(productId);
    }

    [Fact]
    public async Task Handle_WhenSaveFailsOnDelete_ShouldPropagateAndKeepSnapshotIntact()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).WithVersion(5).Build());

        // Act
        var act = () => HandleAsync(new(productId, 6), new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        var snapshot = (await ReadAllAsync(productId)).Single();
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeFalse();
        snapshot.Version.Should().Be(5);
    }

    [Fact]
    public async Task Handle_WhenSaveFailsOnDelete_ShouldStillHaveCalledPublish()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).WithVersion(5).Build());

        // Act
        await FluentActions.Awaiting(() => HandleAsync(new(productId, 6), new ThrowOnSaveInterceptor()))
            .Should().ThrowAsync<DbUpdateException>();

        // Assert
        AssertSuspendRequestedFor(productId);
    }

    [Fact]
    public async Task Handle_WhenSaveFailsOnTombstone_ShouldPropagateAndCreateNothing()
    {
        // Arrange
        var productId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(new(productId, 7), new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        (await ReadAllAsync(productId)).Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenPublishFails_ShouldPropagateAndNotDeleteSnapshot()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).WithVersion(5).Build());
        _publish.Publish(Arg.Any<SuspendProductCartItemsRequested>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("broker down")));

        // Act
        var act = () => HandleAsync(new(productId, 6));

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        (await ReadAllAsync(productId)).Single().IsDeleted.Should().BeFalse();
    }
}