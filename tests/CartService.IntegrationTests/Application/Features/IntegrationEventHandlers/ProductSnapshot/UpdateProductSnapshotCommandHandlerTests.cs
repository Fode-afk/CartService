using CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot;
using CartService.Application.Interfaces.Metrics;
using CartService.Application.Messaging;
using CartService.Domain.Exceptions;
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
public class UpdateProductSnapshotCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private readonly IPublishEndpoint _publish = Substitute.For<IPublishEndpoint>();
    private readonly ICartMetrics _metrics = Substitute.For<ICartMetrics>();

    private async Task HandleAsync(UpdateProductSnapshotCommand command, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        await new UpdateProductSnapshotCommandHandler(context, _publish, _metrics, Time)
            .Handle(command, CancellationToken.None);
    }

    private async Task SeedSnapshotAsync(Domain.Snapshots.ProductSnapshot snapshot)
    {
        await using var context = Db.CreateContext();
        context.ProductSnapshots.Add(snapshot);
        await context.SaveChangesAsync();
    }

    private async Task<Domain.Snapshots.ProductSnapshot> ReadAsync(Guid productId)
    {
        await using var context = Db.CreateContext();
        return await context.ProductSnapshots.IgnoreQueryFilters()
            .AsNoTracking().SingleAsync(p => p.ProductId == productId);
    }

    private void AssertSuspendRequestedFor(Guid productId) =>
        _publish.Received(1).Publish(
            Arg.Is<SuspendProductCartItemsRequested>(m => m.ProductId == productId),
            Arg.Any<CancellationToken>());

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Handle_WhenVersionIsNewer_ShouldApplyVisibilityVersionAndTime(bool before, bool after)
    {
        // Arrange
        var productId = Guid.NewGuid();
        var vendorId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).WithVendorId(vendorId).Visible(before).WithVersion(5).Build());

        // Act
        await HandleAsync(new(productId, after, Version: 6));

        // Assert
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.IsVisiblePublicly.Should().Be(after);
        snapshot.Version.Should().Be(6);
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.VendorId.Should().Be(vendorId);
        snapshot.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_ShouldNotChangeMarkets()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(true).WithMarkets(Market.DE, Market.BY).WithVersion(5).Build());
        var version = (await ReadAsync(productId)).Version;

        // Act
        await HandleAsync(new(productId, false, version + 1));

        // Assert
        (await ReadAsync(productId)).Markets.Should().BeEquivalentTo([Market.DE, Market.BY]);
    }

    [Fact]
    public async Task Handle_ShouldNotTouchOtherProductsOrCarts()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var buyerId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).WithVersion(5).Build());
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(otherId).Visible(true).WithVersion(5).Build());
        var cart = new CartBuilder().WithBuyerId(buyerId).WithItem(productId).Build();
        await SeedCartAsync(cart);

        // Act
        await HandleAsync(new(productId, false, 6));

        // Assert
        using var _ = new AssertionScope();
        (await ReadAsync(otherId)).IsVisiblePublicly.Should().BeTrue();
        (await ReadAsync(otherId)).Version.Should().Be(5);
        var stored = (await ReadCartAsync(buyerId))!;
        stored.Version.Should().Be(cart.Version);
        stored.Items.Single().IsAvailable.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Handle_WhenVisibilityChanges_ShouldPublishRequestOnceForThatProduct(bool before, bool after)
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(before).WithVersion(5).Build());

        // Act
        await HandleAsync(new(productId, after, 6));

        // Assert
        AssertSuspendRequestedFor(productId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_WhenVisibilityIsTheSame_ShouldApplyVersionButNotPublish(bool visible)
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(visible).WithVersion(5).Build());

        // Act
        await HandleAsync(new(productId, visible, 6));

        // Assert
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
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
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(true).WithVersion(5).Build());
        var before = await ReadAsync(productId);

        // Act
        await HandleAsync(new(productId, false, version));

        // Assert
        var after = await ReadAsync(productId);
        using var _ = new AssertionScope();
        after.IsVisiblePublicly.Should().BeTrue();
        after.Version.Should().Be(before.Version);
        after.UpdatedAt.Should().Be(before.UpdatedAt);
        _metrics.Received(1).RecordSnapshotOutdated(nameof(UpdateProductSnapshotCommand));
        _publish.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwice_ShouldApplyAndPublishOnce()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(true).WithVersion(5).Build());
        var command = new UpdateProductSnapshotCommand(productId, false, 6);

        // Act
        await HandleAsync(command);
        Time.Advance(TimeSpan.FromMinutes(1));
        await HandleAsync(command);

        // Assert
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.UpdatedAt.Should().Be(Now);
        AssertSuspendRequestedFor(productId);
        _metrics.Received(1).RecordSnapshotOutdated(nameof(UpdateProductSnapshotCommand));
    }

    [Fact]
    public async Task Handle_WhenMessagesArriveOutOfOrder_ShouldKeepNewestState()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(true).WithVersion(5).Build());

        // Act
        await HandleAsync(new(productId, false, 7));
        await HandleAsync(new(productId, true, 6));

        // Assert
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.Version.Should().Be(7);
        _metrics.Received(1).RecordSnapshotOutdated(nameof(UpdateProductSnapshotCommand));
    }

    [Fact]
    public async Task Handle_WhenSnapshotDoesNotExist_ShouldRecordMetricAndThrowSoBrokerRetries()
    {
        // Arrange
        var productId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(new(productId, true, 2));

        // Assert
        await act.Should().ThrowAsync<SnapshotNotFoundException>();
        using var _ = new AssertionScope();
        _metrics.Received(1).RecordSnapshotNotFound("Product");
        _publish.ReceivedCalls().Should().BeEmpty();
        await using var context = Db.CreateContext();
        (await context.ProductSnapshots.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenSnapshotAppearsAfterFirstAttempt_ShouldApplyOnRedelivery()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var command = new UpdateProductSnapshotCommand(productId, false, 2);
        await FluentActions.Awaiting(() => HandleAsync(command)).Should().ThrowAsync<SnapshotNotFoundException>();

        // Act
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(true).WithVersion(1).Build());
        await HandleAsync(command);

        // Assert
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.Version.Should().Be(2);
        AssertSuspendRequestedFor(productId);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task Handle_WhenTombstoneExists_ShouldStaySilentAndChangeNothing(long version)
    {
        // Arrange
        var productId = Guid.NewGuid();
        var at = Now.AddMinutes(-5);
        await SeedSnapshotAsync(Domain.Snapshots.ProductSnapshot.CreateTombstone(productId, at, version: 7));

        // Act
        var act = () => HandleAsync(new(productId, true, version));

        // Assert
        await act.Should().NotThrowAsync();
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.Version.Should().Be(7);
        snapshot.UpdatedAt.Should().Be(at);
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenRegularSnapshotWasDeleted_ShouldStaySilentAndNotResurrectIt()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).Deleted().Build());
        var before = await ReadAsync(productId);

        // Act
        var act = () => HandleAsync(new(productId, true, before.Version + 10));

        // Assert
        await act.Should().NotThrowAsync();
        var after = await ReadAsync(productId);
        using var _ = new AssertionScope();
        after.IsDeleted.Should().BeTrue();
        after.IsVisiblePublicly.Should().BeFalse();
        after.Version.Should().Be(before.Version);
        _metrics.ReceivedCalls().Should().BeEmpty();
        _publish.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSaveFails_ShouldPropagateAndKeepSnapshotIntact()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(true).WithVersion(5).Build());

        // Act
        var act = () => HandleAsync(new(productId, false, 6), new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.IsVisiblePublicly.Should().BeTrue();
        snapshot.Version.Should().Be(5);
        AssertSuspendRequestedFor(productId);
    }

    [Fact]
    public async Task Handle_WhenPublishFails_ShouldPropagateAndNotApplyUpdate()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(true).WithVersion(5).Build());
        _publish.Publish(Arg.Any<SuspendProductCartItemsRequested>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("broker down")));

        // Act
        var act = () => HandleAsync(new(productId, false, 6));

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        var snapshot = await ReadAsync(productId);
        snapshot.IsVisiblePublicly.Should().BeTrue();
        snapshot.Version.Should().Be(5);
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsChangedConcurrently_ShouldThrowConcurrencyExceptionAndApplyOnRedelivery()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(true).WithVersion(5).Build());

        var competitor = new RunOnceBeforeSaveInterceptor(async () =>
        {
            await using var other = Db.CreateContext();
            var s = await other.ProductSnapshots.SingleAsync(p => p.ProductId == productId);
            s.TryApply(true, Now, version: 6);
            await other.SaveChangesAsync();
        });

        // Act
        var first = () => HandleAsync(new(productId, false, 7), competitor);

        // Assert
        await first.Should().ThrowAsync<DbUpdateConcurrencyException>();

        await HandleAsync(new(productId, false, 7));
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.Version.Should().Be(7);
    }
}