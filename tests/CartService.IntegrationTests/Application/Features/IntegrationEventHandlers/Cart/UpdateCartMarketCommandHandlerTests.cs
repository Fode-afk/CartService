using CartService.Application.Features.IntegrationEventHandlers.Cart;
using CartService.Application.Interfaces.Metrics;
using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Models;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using migApp.Shared.Domain.ValueObjects;
using NSubstitute;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.IntegrationEventHandlers.Cart;

[Collection(DatabaseCollection.Name)]
public class UpdateCartMarketCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private readonly ICartMetrics _metrics = Substitute.For<ICartMetrics>();
    private readonly FakeLogger<UpdateCartMarketCommandHandler> _logger = new();

    private async Task HandleAsync(
        UpdateCartMarketCommand command,
        RecordingDomainEventsDispatcher? dispatcher = null,
        params IInterceptor[] interceptors)
    {
        await using var context = dispatcher is null
            ? Db.CreateContext(interceptors)
            : Db.CreateContext(dispatcher, interceptors);

        var handler = new UpdateCartMarketCommandHandler(context, _metrics, _logger, Time);

        await handler.Handle(command, CancellationToken.None);
    }

    private async Task SeedProductAsync(Guid productId, Market[] markets, bool visible = true)
    {
        await using var context = Db.CreateContext();
        context.ProductSnapshots.Add(new ProductSnapshotBuilder()
            .WithProductId(productId)
            .Visible(visible)
            .WithMarkets(markets)
            .Build());
        await context.SaveChangesAsync();
    }

    private static CartItem ItemOf(Domain.Models.Cart cart, Guid productId) =>
        cart.Items.Single(i => i.ProductId == productId);

    private static CartBuilder CartIn(Guid buyerId, Market market) =>
        new CartBuilder().WithBuyerId(buyerId).WithMarket(market);

    [Fact]
    public async Task Handle_WhenProductIsNotSoldInNewMarket_ShouldChangeMarketAndSuspendItem()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, [Market.DE]);
        var existing = CartIn(buyerId, Market.DE).WithItem(productId, 2).Build();
        await SeedCartAsync(existing);

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        var item = ItemOf(cart!, productId);
        using var _ = new AssertionScope();
        cart!.Market.Should().Be(Market.BY);
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(existing.Version + 1);
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.MarketUnavailable);
        item.Quantity.Should().Be(Qty.Of(2));
    }

    [Fact]
    public async Task Handle_WhenProductIsSoldInNewMarketAndItemWasSuspended_ShouldRestoreItem()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, [Market.BY]);
        await SeedCartAsync(CartIn(buyerId, Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable).Build());

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        var item = ItemOf((await ReadCartAsync(buyerId))!, productId);
        using var _ = new AssertionScope();
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenItemIsSuspendedForAnotherReason_ShouldNotRestoreIt()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, [Market.BY]);
        await SeedCartAsync(CartIn(buyerId, Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock).Build());

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        var item = ItemOf((await ReadCartAsync(buyerId))!, productId);
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
    }

    [Fact]
    public async Task Handle_WithMixedItems_ShouldApplyEachRuleAndReportCounts()
    {
        // Arrange
        var toSuspend = Guid.NewGuid();
        var toRestore = Guid.NewGuid();
        var untouched = Guid.NewGuid();
        await SeedProductAsync(toSuspend, [Market.DE]);
        await SeedProductAsync(toRestore, [Market.BY]);
        await SeedProductAsync(untouched, [Market.BY, Market.DE]);

        var buyerId = Guid.NewGuid();
        await SeedCartAsync(CartIn(buyerId, Market.DE)
            .WithItem(toSuspend)
            .WithSuspendedItem(toRestore, SuspensionReason.MarketUnavailable)
            .WithItem(untouched)
            .Build());

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        var cart = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        ItemOf(cart, toSuspend).IsAvailable.Should().BeFalse();
        ItemOf(cart, toRestore).IsAvailable.Should().BeTrue();
        ItemOf(cart, untouched).IsAvailable.Should().BeTrue();
        _metrics.Received(1).RecordCartItemsSuspended(1, "MarketUnavailable");
        _metrics.Received(1).RecordCartItemsRestored(1);
    }

    [Fact]
    public async Task Handle_WhenProductSnapshotIsMissing_ShouldChangeMarketButLeaveItemAsIs()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedCartAsync(CartIn(buyerId, Market.DE).WithItem(productId).Build());

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        var cart = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        cart.Market.Should().Be(Market.BY);
        ItemOf(cart, productId).IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenProductIsHidden_ShouldNotRestoreSuspendedItem()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, [Market.BY], visible: false);
        await SeedCartAsync(CartIn(buyerId, Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable).Build());

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        ItemOf((await ReadCartAsync(buyerId))!, productId).IsAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_WhenProductIsHiddenAndNotSoldInNewMarket_ShouldLeaveItemAsIs()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, [Market.DE], visible: false);
        await SeedCartAsync(CartIn(buyerId, Market.DE).WithItem(productId).Build());

        // Act
        var act = () => HandleAsync(new(buyerId, "BY"));

        // Assert
        await act.Should().NotThrowAsync();
        ItemOf((await ReadCartAsync(buyerId))!, productId).IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenCartIsEmpty_ShouldStillChangeMarket()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = CartIn(buyerId, Market.DE).Build();
        await SeedCartAsync(existing);

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        var cart = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        cart.Market.Should().Be(Market.BY);
        cart.Version.Should().Be(existing.Version + 1);
    }

    [Theory]
    [InlineData("by", "BY")]
    [InlineData("  fr ", "FR")]
    public async Task Handle_WhenMarketCodeIsLowercaseOrPadded_ShouldNormalizeIt(string code, string expected)
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(CartIn(buyerId, Market.DE).Build());

        // Act
        await HandleAsync(new(buyerId, code));

        // Assert
        (await ReadCartAsync(buyerId))!.Market.Code.Should().Be(expected);
    }

    [Fact]
    public async Task Handle_ShouldChangeOnlyCartOfRequestedBuyer()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        await SeedCartAsync(CartIn(buyerId, Market.DE).Build());
        await SeedCartAsync(CartIn(otherId, Market.DE).Build());

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        using var _ = new AssertionScope();
        (await ReadCartAsync(buyerId))!.Market.Should().Be(Market.BY);
        (await ReadCartAsync(otherId))!.Market.Should().Be(Market.DE);
    }

    [Fact]
    public async Task Handle_WhenMarketIsTheSame_ShouldDoNothing()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, [Market.BY]);
        var existing = CartIn(buyerId, Market.DE).WithItem(productId).Build();
        await SeedCartAsync(existing);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(buyerId, "DE"), dispatcher);

        // Assert
        var cart = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        cart.Version.Should().Be(existing.Version);
        ItemOf(cart, productId).IsAvailable.Should().BeTrue();
        dispatcher.Calls.Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwice_ShouldApplyOnlyFirst()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = CartIn(buyerId, Market.DE).Build();
        await SeedCartAsync(existing);
        var command = new UpdateCartMarketCommand(buyerId, "BY");

        // Act
        await HandleAsync(command);
        Time.Advance(TimeSpan.FromMinutes(1));
        await HandleAsync(command);

        // Assert
        var cart = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        cart.Version.Should().Be(existing.Version + 1);
        cart.UpdatedAt.Should().Be(Now);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("XX")]
    [InlineData("DEU")]
    public async Task Handle_WhenMarketIsInvalid_ShouldLogWarningAndChangeNothingWithoutThrowing(string code)
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = CartIn(buyerId, Market.DE).WithItem(Guid.NewGuid()).Build();
        await SeedCartAsync(existing);

        // Act
        var act = () => HandleAsync(new(buyerId, code));

        // Assert
        await act.Should().NotThrowAsync();
        var cart = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        cart.Market.Should().Be(Market.DE);
        cart.Version.Should().Be(existing.Version);
        _metrics.ReceivedCalls().Should().BeEmpty();
        var record = _logger.Collector.GetSnapshot().Should().ContainSingle().Subject;
        record.Level.Should().Be(LogLevel.Warning);
        record.StructuredState.Should().Contain(p => p.Key == "MarketCode" && Equals(p.Value, code));
    }

    [Fact]
    public async Task Handle_WhenCartDoesNotExist_ShouldCreateEmptyRegisteredCartInRequestedMarket()
    {
        // Arrange
        var buyerId = Guid.NewGuid();

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        cart.Should().NotBeNull();
        cart!.Market.Should().Be(Market.BY);
        cart.IsAnonymous.Should().BeFalse();
        cart.CreatedAt.Should().Be(Now);
        cart.Items.Should().BeEmpty();
        cart.Version.Should().Be(0);
        _metrics.Received(1).RecordCartCreated();
        _metrics.DidNotReceive().RecordCartItemsSuspended(Arg.Any<int>(), Arg.Any<string>());
        _metrics.DidNotReceive().RecordCartItemsRestored(Arg.Any<int>());
    }

    [Fact]
    public async Task Handle_WhenCartDoesNotExist_ShouldDispatchOnlyCartCreated()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(buyerId, "BY"), dispatcher);

        // Assert
        dispatcher.PostBatches.Single().Should().ContainSingle()
            .Which.Should().BeOfType<CartCreatedDomainEvent>().Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public async Task Handle_WhenCartDoesNotExistAndMarketIsInvalid_ShouldNotCreateCartAndLogWarning()
    {
        // Arrange
        var buyerId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(new(buyerId, "garbage"));

        // Assert
        await act.Should().NotThrowAsync();
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(0);
        _metrics.ReceivedCalls().Should().BeEmpty();
        _logger.Collector.GetSnapshot().Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwiceAndCartDoesNotExist_ShouldCreateCartOnce()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var command = new UpdateCartMarketCommand(buyerId, "BY");

        // Act
        await HandleAsync(command);
        await HandleAsync(command);

        // Assert
        var cart = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(1);
        cart.Version.Should().Be(0);
        _metrics.Received(1).RecordCartCreated();
    }

    [Fact]
    public async Task Handle_WhenCreateCartMessageArrivesAfterwards_ShouldKeepMarketFromUpdate()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await HandleAsync(new UpdateCartMarketCommand(buyerId, "BY"));

        // Act
        await using var context = Db.CreateContext();
        await new CreateCartCommandHandler(context, _metrics, new FakeLogger<CreateCartCommandHandler>(), Time)
            .Handle(new CreateCartCommand(buyerId, "DE"), CancellationToken.None);

        // Assert
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(1);
        (await ReadCartAsync(buyerId))!.Market.Should().Be(Market.BY);
    }

    [Fact]
    public async Task Handle_WhenCartIsCreatedConcurrently_ShouldThrowAndApplyMarketOnRedelivery()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var command = new UpdateCartMarketCommand(buyerId, "BY");

        // Act
        var first = () => HandleAsync(command, null, new InsertConflictingCartInterceptor(Db, buyerId));

        // Assert
        await first.Should().ThrowAsync<DbUpdateException>();
        (await CountCartsAsync()).Should().Be(1);
        _metrics.DidNotReceive().RecordCartCreated();

        await HandleAsync(command);

        var cart = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        cart.Market.Should().Be(Market.BY);
        cart.Version.Should().Be(1);
        (await CountCartsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Handle_WhenCartCreationSaveFails_ShouldPropagateWithoutMetric()
    {
        // Arrange
        var buyerId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(new(buyerId, "BY"), null, new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        using var _ = new AssertionScope();
        _metrics.DidNotReceive().RecordCartCreated();
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenItemsAreSuspended_ShouldRecordMetricsWithReasonName()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, [Market.DE]);
        await SeedCartAsync(CartIn(buyerId, Market.DE).WithItem(productId).Build());

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        using var _ = new AssertionScope();
        _metrics.Received(1).RecordCartItemsSuspended(1, "MarketUnavailable");
        _metrics.DidNotReceive().RecordCartItemsRestored(Arg.Any<int>());
        _metrics.DidNotReceive().RecordCartNotFound();
    }

    [Fact]
    public async Task Handle_WhenNothingChangedInItems_ShouldNotRecordItemMetrics()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(CartIn(buyerId, Market.DE).Build());

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        using var _ = new AssertionScope();
        _metrics.DidNotReceive().RecordCartItemsSuspended(Arg.Any<int>(), Arg.Any<string>());
        _metrics.DidNotReceive().RecordCartItemsRestored(Arg.Any<int>());
    }

    [Fact]
    public async Task Handle_WhenItemsAreSuspendedAndRestored_ShouldDispatchMarketUpdatedThenItemsEvents()
    {
        // Arrange
        var suspend = Guid.NewGuid();
        var restore = Guid.NewGuid();
        await SeedProductAsync(suspend, [Market.DE]);
        await SeedProductAsync(restore, [Market.BY]);
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(CartIn(buyerId, Market.DE)
            .WithItem(suspend)
            .WithSuspendedItem(restore, SuspensionReason.MarketUnavailable)
            .Build());
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(buyerId, "BY"), dispatcher);

        // Assert
        dispatcher.PostBatches.Single().Select(e => e.GetType()).Should().Equal(
            typeof(CartMarketUpdatedDomainEvent),
            typeof(CartItemsSuspendedDomainEvent),
            typeof(CartItemsRestoredDomainEvent));
    }

    [Fact]
    public async Task Handle_WhenSaveFails_ShouldPropagateAndNotRecordItemMetrics()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(CartIn(buyerId, Market.DE).Build());

        // Act
        var act = () => HandleAsync(new(buyerId, "BY"), null, new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        using var _ = new AssertionScope();
        (await ReadCartAsync(buyerId))!.Market.Should().Be(Market.DE);
        _metrics.DidNotReceive().RecordCartItemsSuspended(Arg.Any<int>(), Arg.Any<string>());
        _metrics.DidNotReceive().RecordCartItemsRestored(Arg.Any<int>());
    }

    [Fact]
    public async Task Handle_WhenProductSnapshotIsDeleted_ShouldLeaveItemAsIs()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await using (var seed = Db.CreateContext())
        {
            seed.ProductSnapshots.Add(new ProductSnapshotBuilder()
                .WithProductId(productId).WithMarkets(Market.DE).Deleted().Build());
            await seed.SaveChangesAsync();
        }
        await SeedCartAsync(CartIn(buyerId, Market.DE).WithItem(productId).Build());

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        ItemOf((await ReadCartAsync(buyerId))!, productId).IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenCartIsChangedConcurrently_ShouldThrowWithoutMetricsAndSucceedOnRedelivery()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, [Market.DE]);
        await SeedCartAsync(CartIn(buyerId, Market.DE).WithItem(productId).Build());
        var command = new UpdateCartMarketCommand(buyerId, "BY");

        var competitor = new RunOnceBeforeSaveInterceptor(async () =>
        {
            await using var other = Db.CreateContext();
            var cart = await other.Carts.Include(c => c.Items).SingleAsync(c => c.BuyerId == buyerId);
            cart.AddItem(Guid.NewGuid(), Guid.NewGuid(), [Market.DE], Guid.NewGuid(), Qty.Of(1), Qty.Of(10), Now);
            await other.SaveChangesAsync();
        });

        // Act
        var first = () => HandleAsync(command, null, competitor);

        // Assert
        await first.Should().ThrowAsync<DbUpdateConcurrencyException>();
        _metrics.DidNotReceive().RecordCartItemsSuspended(Arg.Any<int>(), Arg.Any<string>());
        (await ReadCartAsync(buyerId))!.Market.Should().Be(Market.DE);

        await HandleAsync(command);
        var result = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        result.Market.Should().Be(Market.BY);
        result.Items.Should().HaveCount(2);
        ItemOf(result, productId).IsAvailable.Should().BeFalse();
        _metrics.Received(1).RecordCartItemsSuspended(1, "MarketUnavailable");
    }
}