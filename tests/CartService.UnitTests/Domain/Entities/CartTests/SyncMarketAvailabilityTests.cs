using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class SyncMarketAvailabilityTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    private static CartBuilder CartIn(Market market) =>
        new CartBuilder().WithMarket(market).WithoutDomainEvents();

    private static CartItem ItemOf(Cart cart, Guid productId) =>
        cart.Items.Single(i => i.ProductId == productId);

    private static void AssertCartUnchanged(Cart cart, long versionBefore, DateTimeOffset? updatedAtBefore)
    {
        using var _ = new AssertionScope();
        cart.Version.Should().Be(versionBefore);
        cart.UpdatedAt.Should().Be(updatedAtBefore);
        cart.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void SyncMarketAvailability_WhenCartIsEmpty_ShouldReturnNoChangesAndNotChangeCart()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        var outcome = cart.SyncMarketAvailability(ProductMarketMap.Empty, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.Should().Be(default(MarketSyncOutcome));
        outcome.HasChanges.Should().BeFalse();
        AssertCartUnchanged(cart, 0, null);
    }

    [Fact]
    public void SyncMarketAvailability_WhenAllItemsAreAvailableInCartMarket_ShouldReturnNoChangesAndNotChangeCart()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;
        var itemUpdatedAtBefore = ItemOf(cart, productId).UpdatedAt;

        // Act
        var outcome = cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.DE, Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        ItemOf(cart, productId).IsAvailable.Should().BeTrue();
        ItemOf(cart, productId).UpdatedAt.Should().Be(itemUpdatedAtBefore);
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SyncMarketAvailability_WhenProductIsMissingInProductMarkets_ShouldSkipItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var outcome = cart.SyncMarketAvailability(ProductMarketMap.Empty, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        ItemOf(cart, productId).IsAvailable.Should().BeTrue();
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SyncMarketAvailability_WhenSuspendedItemProductIsMissingInProductMarkets_ShouldKeepItSuspended()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithSuspendedItem(productId, SuspensionReason.MarketUnavailable).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var outcome = cart.SyncMarketAvailability(ProductMarketMap.Empty, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        ItemOf(cart, productId).IsAvailable.Should().BeFalse();
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SyncMarketAvailability_WhenItemAlreadySuspendedWithSameReason_ShouldNotCountItAndNotChangeCart()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithSuspendedItem(productId, SuspensionReason.MarketUnavailable).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;
        var itemUpdatedAtBefore = ItemOf(cart, productId).UpdatedAt;

        // Act
        var outcome = cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        ItemOf(cart, productId).SuspensionReasons.Should().ContainSingle();
        ItemOf(cart, productId).UpdatedAt.Should().Be(itemUpdatedAtBefore);
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SyncMarketAvailability_WhenProductIsNotAvailableInCartMarket_ShouldSuspendItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();

        // Act
        var outcome = cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.BY, Market.FR])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 1, Restored: 0));
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.MarketUnavailable);
        item.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void SyncMarketAvailability_WhenItemsSuspended_ShouldSetUpdatedAtAndIncrementVersionOnce()
    {
        // Arrange
        var productA = Guid.NewGuid();
        var productB = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productA).WithItem(productB).Build();
        var versionBefore = cart.Version;

        // Act
        cart.SyncMarketAvailability(
            ProductMarketMap.Of((productA, [Market.BY]), (productB, [Market.BY])),
            SuspensionReason.MarketUnavailable,
            Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void SyncMarketAvailability_WhenItemsSuspended_ShouldRaiseOnlyItemsSuspendedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithBuyerId(buyerId).WithItem(productId).Build();

        // Act
        cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemsSuspendedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void SyncMarketAvailability_WhenProductBecameAvailableAndItemWasSuspended_ShouldRestoreItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithSuspendedItem(productId, SuspensionReason.MarketUnavailable).Build();

        // Act
        var outcome = cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.DE])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 0, Restored: 1));
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
        item.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void SyncMarketAvailability_WhenItemsRestored_ShouldSetUpdatedAtAndIncrementVersionOnce()
    {
        // Arrange
        var productA = Guid.NewGuid();
        var productB = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productA, SuspensionReason.MarketUnavailable)
            .WithSuspendedItem(productB, SuspensionReason.MarketUnavailable)
            .Build();
        var versionBefore = cart.Version;

        // Act
        cart.SyncMarketAvailability(
            ProductMarketMap.Of((productA, [Market.DE]), (productB, [Market.DE])),
            SuspensionReason.MarketUnavailable,
            Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void SyncMarketAvailability_WhenItemsRestored_ShouldRaiseOnlyItemsRestoredEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable)
            .Build();

        // Act
        cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.DE])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemsRestoredDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void SyncMarketAvailability_WhenItemSuspendedWithAnotherReason_ShouldNotRestoreIt()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithSuspendedItem(productId, SuspensionReason.OutOfStock).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var outcome = cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.DE])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        outcome.HasChanges.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SyncMarketAvailability_WhenUnavailableItemHasAnotherReason_ShouldAddMarketReasonAndKeepExisting()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithSuspendedItem(productId, SuspensionReason.OutOfStock).Build();

        // Act
        var outcome = cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 1, Restored: 0));
        ItemOf(cart, productId).SuspensionReasons.Should()
            .BeEquivalentTo([SuspensionReason.OutOfStock, SuspensionReason.MarketUnavailable]);
    }

    [Fact]
    public void SyncMarketAvailability_WhenItemHasTwoReasonsAndMarketReasonIsRestored_ShouldRemoveOnlyMarketReason()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithSuspendedItem(productId, SuspensionReason.MarketUnavailable).Build();
        ItemOf(cart, productId).Suspend(SuspensionReason.OutOfStock, Now.AddMinutes(-1));

        // Act
        var outcome = cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.DE])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 0, Restored: 1));
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.IsAvailable.Should().BeFalse();
    }

    [Fact]
    public void SyncMarketAvailability_WithMixedItems_ShouldApplyEachRuleAndCountOnlyRealChanges()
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
        var versionBefore = cart.Version;

        var productMarkets = ProductMarketMap.Of(
            (toSuspend, [Market.BY]),
            (toRestore, [Market.DE]),
            (untouched, [Market.DE, Market.BY]),
            (alreadySuspended, [Market.BY]));

        // Act
        var outcome = cart.SyncMarketAvailability(productMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 1, Restored: 1));
        ItemOf(cart, toSuspend).IsAvailable.Should().BeFalse();
        ItemOf(cart, toRestore).IsAvailable.Should().BeTrue();
        ItemOf(cart, untouched).IsAvailable.Should().BeTrue();
        ItemOf(cart, noData).IsAvailable.Should().BeTrue();
        ItemOf(cart, alreadySuspended).IsAvailable.Should().BeFalse();
        cart.Version.Should().Be(versionBefore + 1);
        cart.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void SyncMarketAvailability_WhenItemsSuspendedAndRestored_ShouldRaiseEachItemsEventOnceInOrder()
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

        var productMarkets = ProductMarketMap.Of(
            (suspendA, [Market.BY]),
            (suspendB, [Market.BY]),
            (restoreA, [Market.DE]),
            (restoreB, [Market.DE]));

        // Act
        var outcome = cart.SyncMarketAvailability(productMarkets, SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        outcome.Should().Be(new MarketSyncOutcome(Suspended: 2, Restored: 2));
        cart.DomainEvents.Select(e => e.GetType()).Should().Equal(
            typeof(CartItemsSuspendedDomainEvent),
            typeof(CartItemsRestoredDomainEvent));
    }

    [Fact]
    public void SyncMarketAvailability_ShouldNotChangeCartMarketOrRaiseMarketUpdatedEvent()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();

        // Act
        cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Market.Should().Be(Market.DE);
        cart.DomainEvents.Should().NotContain(e => e is CartMarketUpdatedDomainEvent);
    }

    [Fact]
    public void SyncMarketAvailability_CalledTwiceWithSameData_ShouldApplyOnlyFirstCall()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var markets = ProductMarketMap.Of((productId, [Market.BY]));
        var cart = CartIn(Market.DE).WithItem(productId).Build();
        var versionBefore = cart.Version;

        // Act
        var first = cart.SyncMarketAvailability(markets, SuspensionReason.MarketUnavailable, Now);
        var second = cart.SyncMarketAvailability(markets, SuspensionReason.MarketUnavailable, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        first.Should().Be(new MarketSyncOutcome(Suspended: 1, Restored: 0));
        second.Should().Be(default(MarketSyncOutcome));
        cart.Version.Should().Be(versionBefore + 1);
        cart.UpdatedAt.Should().Be(Now);
        cart.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void SyncMarketAvailability_WhenProductMarketsChangeBackAndForth_ShouldSuspendThenRestore()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();

        // Act
        var suspend = cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.BY])), SuspensionReason.MarketUnavailable, Now);
        var restore = cart.SyncMarketAvailability(
            ProductMarketMap.Of((productId, [Market.DE])), SuspensionReason.MarketUnavailable, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        suspend.Should().Be(new MarketSyncOutcome(Suspended: 1, Restored: 0));
        restore.Should().Be(new MarketSyncOutcome(Suspended: 0, Restored: 1));
        ItemOf(cart, productId).IsAvailable.Should().BeTrue();
    }
}