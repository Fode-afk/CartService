using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class SetProductItemsSuspensionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    private static CartBuilder CartIn(Market market) =>
        new CartBuilder().WithMarket(market).WithoutDomainEvents();

    private static CartItem ItemOf(Cart cart, Guid variantId) =>
        cart.Items.Single(i => i.VariantId == variantId);

    private static void AssertCartUnchanged(Cart cart, long versionBefore, DateTimeOffset? updatedAtBefore)
    {
        using var _ = new AssertionScope();
        cart.Version.Should().Be(versionBefore);
        cart.UpdatedAt.Should().Be(updatedAtBefore);
        cart.DomainEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SetProductItemsSuspension_WhenCartIsEmpty_ShouldReturnZeroAndNotChangeCart(bool suspend)
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        var changed = cart.SetProductItemsSuspension(Guid.NewGuid(), SuspensionReason.OutOfStock, suspend, Now);

        // Assert
        using var _ = new AssertionScope();
        changed.Should().Be(0);
        AssertCartUnchanged(cart, 0, null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SetProductItemsSuspension_WhenProductIsNotInCart_ShouldReturnZeroAndNotTouchOtherItems(
        bool suspend)
    {
        // Arrange
        var otherProduct = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(otherProduct, SuspensionReason.OutOfStock)
            .Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;
        var itemUpdatedAtBefore = cart.Items.Single().UpdatedAt;

        // Act
        var changed = cart.SetProductItemsSuspension(Guid.NewGuid(), SuspensionReason.OutOfStock, suspend, Now);

        // Assert
        using var _ = new AssertionScope();
        changed.Should().Be(0);
        cart.Items.Single().SuspensionReasons.Should().ContainSingle();
        cart.Items.Single().UpdatedAt.Should().Be(itemUpdatedAtBefore);
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SetProductItemsSuspension_WhenVariantIdIsPassedInsteadOfProductId_ShouldReturnZero()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 1, variantId).Build();

        // Act
        var changed = cart.SetProductItemsSuspension(variantId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        changed.Should().Be(0);
        cart.Items.Single().IsAvailable.Should().BeTrue();
    }

    [Fact]
    public void SetProductItemsSuspension_WhenProductHasOneItem_ShouldReturnOneAndSuspendItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId, 2, variantId).Build();

        // Act
        var changed = cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        var item = ItemOf(cart, variantId);
        using var _ = new AssertionScope();
        changed.Should().Be(1);
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.UpdatedAt.Should().Be(Now);
        item.Quantity.Should().Be(Qty.Of(2));
    }

    [Fact]
    public void SetProductItemsSuspension_WhenProductHasSeveralVariants_ShouldSuspendAllOfThem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItem(productId, 1, Guid.NewGuid())
            .WithItem(productId, 2, Guid.NewGuid())
            .WithItem(productId, 3, Guid.NewGuid())
            .Build();

        // Act
        var changed = cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        changed.Should().Be(3);
        cart.Items.Should().OnlyContain(i => !i.IsAvailable);
        cart.Items.Should().OnlyContain(i => i.UpdatedAt == Now);
    }

    [Fact]
    public void SetProductItemsSuspension_ShouldNotTouchItemsOfOtherProducts()
    {
        // Arrange
        var targetProduct = Guid.NewGuid();
        var otherProduct = Guid.NewGuid();
        var otherVariant = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItem(targetProduct)
            .WithItem(otherProduct, 4, otherVariant)
            .Build();
        var otherUpdatedAtBefore = ItemOf(cart, otherVariant).UpdatedAt;

        // Act
        cart.SetProductItemsSuspension(targetProduct, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        ItemOf(cart, otherVariant).IsAvailable.Should().BeTrue();
        ItemOf(cart, otherVariant).UpdatedAt.Should().Be(otherUpdatedAtBefore);
        ItemOf(cart, otherVariant).Quantity.Should().Be(Qty.Of(4));
    }

    [Fact]
    public void SetProductItemsSuspension_WhenSomeItemsAlreadyHaveReason_ShouldCountOnlyRealChanges()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var alreadySuspended = Guid.NewGuid();
        var notSuspended = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock, quantity: 1, alreadySuspended)
            .WithItem(productId, 1, notSuspended)
            .Build();
        var alreadyUpdatedAtBefore = ItemOf(cart, alreadySuspended).UpdatedAt;

        // Act
        var changed = cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        changed.Should().Be(1);
        ItemOf(cart, alreadySuspended).SuspensionReasons.Should().ContainSingle();
        ItemOf(cart, alreadySuspended).UpdatedAt.Should().Be(alreadyUpdatedAtBefore);
        ItemOf(cart, notSuspended).IsAvailable.Should().BeFalse();
    }

    [Fact]
    public void SetProductItemsSuspension_WhenAllItemsAlreadyHaveReason_ShouldReturnZeroAndNotChangeCart()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock)
            .Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var changed = cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        changed.Should().Be(0);
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SetProductItemsSuspension_WhenItemSuspendedWithAnotherReason_ShouldAddSecondReason()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable, quantity: 1, variantId)
            .Build();

        // Act
        var changed = cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        changed.Should().Be(1);
        ItemOf(cart, variantId).SuspensionReasons.Should()
            .BeEquivalentTo([SuspensionReason.MarketUnavailable, SuspensionReason.OutOfStock]);
    }

    [Fact]
    public void SetProductItemsSuspension_WhenSuspending_ShouldSetCartUpdatedAtAndIncrementVersionOnce()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItem(productId)
            .WithItem(productId)
            .WithItem(productId)
            .Build();
        var versionBefore = cart.Version;

        // Act
        cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void SetProductItemsSuspension_WhenSuspendingSeveralItems_ShouldRaiseSingleItemsSuspendedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithItem(productId)
            .WithItem(productId)
            .Build();

        // Act
        cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemsSuspendedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void SetProductItemsSuspension_WhenRestoringSeveralVariants_ShouldRestoreAllOfThem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock)
            .Build();

        // Act
        var changed = cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: false, Now);

        // Assert
        using var _ = new AssertionScope();
        changed.Should().Be(2);
        cart.Items.Should().OnlyContain(i => i.IsAvailable);
        cart.Items.Should().OnlyContain(i => i.SuspensionReasons.Count == 0);
        cart.Items.Should().OnlyContain(i => i.UpdatedAt == Now);
    }

    [Fact]
    public void SetProductItemsSuspension_WhenRestoring_ShouldSetCartUpdatedAtAndIncrementVersionOnce()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock)
            .Build();
        var versionBefore = cart.Version;

        // Act
        cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: false, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void SetProductItemsSuspension_WhenRestoringSeveralItems_ShouldRaiseSingleItemsRestoredEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock)
            .Build();

        // Act
        cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: false, Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemsRestoredDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void SetProductItemsSuspension_WhenRestoringAndOnlySomeItemsHaveReason_ShouldCountOnlyRealChanges()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var withReason = Guid.NewGuid();
        var withAnotherReason = Guid.NewGuid();
        var notSuspended = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.OutOfStock, quantity: 1, withReason)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable, quantity: 1, withAnotherReason)
            .WithItem(productId, 1, notSuspended)
            .Build();

        // Act
        var changed = cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: false, Now);

        // Assert
        using var _ = new AssertionScope();
        changed.Should().Be(1);
        ItemOf(cart, withReason).IsAvailable.Should().BeTrue();
        ItemOf(cart, withAnotherReason).SuspensionReasons.Should().ContainSingle()
            .Which.Should().Be(SuspensionReason.MarketUnavailable);
        ItemOf(cart, notSuspended).IsAvailable.Should().BeTrue();
    }

    [Fact]
    public void SetProductItemsSuspension_WhenRestoringReasonThatNoItemHas_ShouldReturnZeroAndNotChangeCart()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable)
            .WithItem(productId)
            .Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var changed = cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: false, Now);

        // Assert
        using var _ = new AssertionScope();
        changed.Should().Be(0);
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SetProductItemsSuspension_WhenRestoringOneOfTwoReasons_ShouldCountItAndKeepItemUnavailable()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable, quantity: 1, variantId)
            .Build();
        ItemOf(cart, variantId).Suspend(SuspensionReason.OutOfStock, Now.AddMinutes(-1));

        // Act
        var changed = cart.SetProductItemsSuspension(
            productId, SuspensionReason.MarketUnavailable, suspend: false, Now);

        // Assert
        var item = ItemOf(cart, variantId);
        using var _ = new AssertionScope();
        changed.Should().Be(1);
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.IsAvailable.Should().BeFalse();
        cart.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<CartItemsRestoredDomainEvent>();
    }

    [Fact]
    public void SetProductItemsSuspension_CalledTwiceWithSameArguments_ShouldApplyOnlyFirstCall()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).WithItem(productId).Build();
        var versionBefore = cart.Version;

        // Act
        var first = cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: true, Now);
        var second = cart.SetProductItemsSuspension(
            productId, SuspensionReason.OutOfStock, suspend: true, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        first.Should().Be(2);
        second.Should().Be(0);
        cart.Version.Should().Be(versionBefore + 1);
        cart.UpdatedAt.Should().Be(Now);
        cart.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void SetProductItemsSuspension_WhenSuspendedThenRestored_ShouldReturnToAvailableStateAndBumpVersionTwice()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).WithItem(productId).Build();
        var versionBefore = cart.Version;

        // Act
        var suspended = cart.SetProductItemsSuspension(productId, SuspensionReason.OutOfStock, suspend: true, Now);
        var restored = cart.SetProductItemsSuspension(
            productId, SuspensionReason.OutOfStock, suspend: false, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        suspended.Should().Be(2);
        restored.Should().Be(2);
        cart.Items.Should().OnlyContain(i => i.IsAvailable);
        cart.Version.Should().Be(versionBefore + 2);
        cart.UpdatedAt.Should().Be(Now.AddMinutes(1));
        cart.DomainEvents.Select(e => e.GetType()).Should().Equal(
            typeof(CartItemsSuspendedDomainEvent),
            typeof(CartItemsRestoredDomainEvent));
    }
}