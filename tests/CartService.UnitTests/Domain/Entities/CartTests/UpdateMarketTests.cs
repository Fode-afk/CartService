using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class UpdateMarketTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    private static readonly IReadOnlyDictionary<Guid, IReadOnlyCollection<Market>> NoProductMarkets =
        new Dictionary<Guid, IReadOnlyCollection<Market>>();

    private static IReadOnlyDictionary<Guid, IReadOnlyCollection<Market>> ProductMarkets(
        params (Guid ProductId, Market[] Markets)[] entries) =>
        entries.ToDictionary(e => e.ProductId, e => (IReadOnlyCollection<Market>)e.Markets);

    private static CartBuilder CartIn(Market market) =>
        new CartBuilder().WithMarket(market).WithoutDomainEvents();

    private static CartItem ItemOf(Cart cart, Guid productId) =>
        cart.Items.Single(i => i.ProductId == productId);

    [Fact]
    public void UpdateMarket_WhenMarketIsTheSame_ShouldReturnDefaultOutcome()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        var outcome = cart.UpdateMarket(Market.DE, NoProductMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.Should().Be(default(MarketSyncOutcome));
        outcome.HasChanges.Should().BeFalse();
    }

    [Fact]
    public void UpdateMarket_WhenMarketIsTheSame_ShouldNotChangeStateOrRaiseEvents()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        cart.UpdateMarket(Market.DE, NoProductMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Market.Should().Be(Market.DE);
        cart.Version.Should().Be(0);
        cart.UpdatedAt.Should().BeNull();
        cart.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void UpdateMarket_WhenMarketIsTheSame_ShouldNotTouchItems()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();
        var itemUpdatedAtBefore = ItemOf(cart, productId).UpdatedAt;

        // Act
        cart.UpdateMarket(
            Market.DE, ProductMarkets((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        ItemOf(cart, productId).IsAvailable.Should().BeTrue();
        ItemOf(cart, productId).UpdatedAt.Should().Be(itemUpdatedAtBefore);
    }

    [Fact]
    public void UpdateMarket_WhenMarketIsDifferent_ShouldChangeMarket()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        cart.UpdateMarket(Market.BY, NoProductMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        cart.Market.Should().Be(Market.BY);
    }

    [Fact]
    public void UpdateMarket_WhenMarketIsDifferent_ShouldSetUpdatedAtAndIncrementVersionOnce()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();
        var versionBefore = cart.Version;

        // Act
        cart.UpdateMarket(
            Market.BY, ProductMarkets((productId, [Market.DE])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void UpdateMarket_WhenCartIsEmpty_ShouldStillChangeMarketAndBumpVersion()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        var outcome = cart.UpdateMarket(Market.BY, NoProductMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        cart.Market.Should().Be(Market.BY);
        cart.Version.Should().Be(1);
        cart.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void UpdateMarket_CalledTwiceWithSameNewMarket_ShouldApplyOnlyFirstCall()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        cart.UpdateMarket(Market.BY, NoProductMarkets, SuspensionReason.MarketUnavailable, Now);

        // Act
        var outcome = cart.UpdateMarket(
            Market.BY, NoProductMarkets, SuspensionReason.MarketUnavailable, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        outcome.Should().Be(default(MarketSyncOutcome));
        cart.Version.Should().Be(1);
        cart.UpdatedAt.Should().Be(Now);
        cart.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void UpdateMarket_WhenProductIsNotAvailableInNewMarket_ShouldSuspendItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();

        // Act
        var outcome = cart.UpdateMarket(
            Market.BY, ProductMarkets((productId, [Market.DE, Market.FR])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 1, Restored: 0));
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.MarketUnavailable);
        item.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void UpdateMarket_WhenProductIsAvailableInNewMarketAndItemWasSuspended_ShouldRestoreItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable)
            .Build();

        // Act
        var outcome = cart.UpdateMarket(
            Market.BY, ProductMarkets((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 0, Restored: 1));
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
        item.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void UpdateMarket_WhenProductIsAvailableInNewMarketAndItemIsNotSuspended_ShouldNotChangeItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();
        var itemUpdatedAtBefore = ItemOf(cart, productId).UpdatedAt;

        // Act
        var outcome = cart.UpdateMarket(
            Market.BY, ProductMarkets((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        item.IsAvailable.Should().BeTrue();
        item.UpdatedAt.Should().Be(itemUpdatedAtBefore);
    }

    [Fact]
    public void UpdateMarket_WhenProductIsMissingInProductMarkets_ShouldSkipItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();

        // Act
        var outcome = cart.UpdateMarket(Market.BY, NoProductMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        ItemOf(cart, productId).IsAvailable.Should().BeTrue();
    }

    [Fact]
    public void UpdateMarket_WhenSuspendedItemProductIsMissingInProductMarkets_ShouldKeepItSuspended()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable)
            .Build();

        // Act
        var outcome = cart.UpdateMarket(Market.BY, NoProductMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        ItemOf(cart, productId).IsAvailable.Should().BeFalse();
    }

    [Fact]
    public void UpdateMarket_WhenItemAlreadySuspendedWithSameReason_ShouldNotCountItAgain()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable)
            .Build();
        var itemUpdatedAtBefore = ItemOf(cart, productId).UpdatedAt;

        // Act
        var outcome = cart.UpdateMarket(
            Market.BY, ProductMarkets((productId, [Market.DE])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle();
        item.UpdatedAt.Should().Be(itemUpdatedAtBefore);
    }

    [Fact]
    public void UpdateMarket_WhenItemSuspendedWithAnotherReason_ShouldNotRestoreIt()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock)
            .Build();

        // Act
        var outcome = cart.UpdateMarket(
            Market.BY, ProductMarkets((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.IsAvailable.Should().BeFalse();
    }

    [Fact]
    public void UpdateMarket_WhenItemHasTwoReasonsAndMarketReasonIsRestored_ShouldRemoveOnlyMarketReason()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable)
            .Build();
        ItemOf(cart, productId).Suspend(SuspensionReason.OutOfStock, Now.AddMinutes(-1));

        // Act
        var outcome = cart.UpdateMarket(
            Market.BY, ProductMarkets((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 0, Restored: 1));
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.IsAvailable.Should().BeFalse();
    }


    [Fact]
    public void UpdateMarket_WithMixedItems_ShouldApplyEachRuleAndCountOnlyRealChanges()
    {
        // Arrange
        var toSuspend = Guid.NewGuid();
        var toRestore = Guid.NewGuid();
        var untouched = Guid.NewGuid();
        var noData = Guid.NewGuid();
        var alreadySuspended = Guid.NewGuid();

        var cart = CartIn(Market.DE)
            .WithItem(toSuspend)
            .WithSuspendedItem(toRestore, SuspensionReason.MarketUnavailable)
            .WithItem(untouched)
            .WithItem(noData)
            .WithSuspendedItem(alreadySuspended, SuspensionReason.MarketUnavailable)
            .Build();

        var productMarkets = ProductMarkets(
            (toSuspend, [Market.DE]),
            (toRestore, [Market.BY]),
            (untouched, [Market.BY, Market.DE]),
            (alreadySuspended, [Market.DE]));

        // Act
        var outcome = cart.UpdateMarket(Market.BY, productMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 1, Restored: 1));
        ItemOf(cart, toSuspend).IsAvailable.Should().BeFalse();
        ItemOf(cart, toRestore).IsAvailable.Should().BeTrue();
        ItemOf(cart, untouched).IsAvailable.Should().BeTrue();
        ItemOf(cart, noData).IsAvailable.Should().BeTrue();
        ItemOf(cart, alreadySuspended).IsAvailable.Should().BeFalse();
    }

    [Fact]
    public void UpdateMarket_WhenMarketIsDifferent_ShouldRaiseCartMarketUpdatedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithBuyerId(buyerId).Build();

        // Act
        cart.UpdateMarket(Market.BY, NoProductMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartMarketUpdatedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void UpdateMarket_WhenItemsSuspended_ShouldRaiseMarketUpdatedThenItemsSuspendedEvent()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithBuyerId(buyerId).WithItem(productId).Build();

        // Act
        cart.UpdateMarket(
            Market.BY, ProductMarkets((productId, [Market.DE])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.DomainEvents.Select(e => e.GetType()).Should().Equal(
            typeof(CartMarketUpdatedDomainEvent),
            typeof(CartItemsSuspendedDomainEvent));
        cart.DomainEvents.OfType<CartItemsSuspendedDomainEvent>().Single()
            .BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void UpdateMarket_WhenItemsRestored_ShouldRaiseMarketUpdatedThenItemsRestoredEvent()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable)
            .Build();

        // Act
        cart.UpdateMarket(
            Market.BY, ProductMarkets((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.DomainEvents.Select(e => e.GetType()).Should().Equal(
            typeof(CartMarketUpdatedDomainEvent),
            typeof(CartItemsRestoredDomainEvent));
        cart.DomainEvents.OfType<CartItemsRestoredDomainEvent>().Single()
            .BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void UpdateMarket_WhenItemsSuspendedAndRestored_ShouldRaiseEachItemsEventOnce()
    {
        // Arrange
        var suspendA = Guid.NewGuid();
        var suspendB = Guid.NewGuid();
        var restoreA = Guid.NewGuid();
        var restoreB = Guid.NewGuid();

        var cart = CartIn(Market.DE)
            .WithItem(suspendA)
            .WithItem(suspendB)
            .WithSuspendedItem(restoreA, SuspensionReason.MarketUnavailable)
            .WithSuspendedItem(restoreB, SuspensionReason.MarketUnavailable)
            .Build();

        var productMarkets = ProductMarkets(
            (suspendA, [Market.DE]),
            (suspendB, [Market.DE]),
            (restoreA, [Market.BY]),
            (restoreB, [Market.BY]));

        // Act
        var outcome = cart.UpdateMarket(Market.BY, productMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 2, Restored: 2));
        cart.DomainEvents.Select(e => e.GetType()).Should().Equal(
            typeof(CartMarketUpdatedDomainEvent),
            typeof(CartItemsSuspendedDomainEvent),
            typeof(CartItemsRestoredDomainEvent));
    }

    [Fact]
    public void UpdateMarket_WhenNoItemsChanged_ShouldRaiseOnlyMarketUpdatedEvent()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();

        // Act
        cart.UpdateMarket(
            Market.BY, ProductMarkets((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartMarketUpdatedDomainEvent>();
    }


    [Fact]
    public void UpdateMarket_WhenSwitchedAwayAndBack_ShouldSuspendAndThenRestoreItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var markets = ProductMarkets((productId, [Market.DE]));
        var cart = CartIn(Market.DE).WithItem(productId).Build();

        // Act
        var toBy = cart.UpdateMarket(Market.BY, markets, SuspensionReason.MarketUnavailable, Now);
        var backToDe = cart.UpdateMarket(Market.DE, markets, SuspensionReason.MarketUnavailable, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        toBy.Should().Be(new MarketSyncOutcome(Suspended: 1, Restored: 0));
        backToDe.Should().Be(new MarketSyncOutcome(Suspended: 0, Restored: 1));
        ItemOf(cart, productId).IsAvailable.Should().BeTrue();
    }
}