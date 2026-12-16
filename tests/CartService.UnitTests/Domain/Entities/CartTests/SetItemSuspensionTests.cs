using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class SetItemSuspensionTests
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
    public void SetItemSuspension_WhenCartIsEmpty_ShouldReturnFalseAndNotChangeCart(bool suspend)
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        var result = cart.SetItemSuspension(Guid.NewGuid(), SuspensionReason.OutOfStock, suspend, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        AssertCartUnchanged(cart, 0, null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SetItemSuspension_WhenVariantIsNotInCart_ShouldReturnFalseAndNotTouchOtherItems(bool suspend)
    {
        // Arrange
        var existingVariant = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock, quantity: 1, existingVariant)
            .Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;
        var itemUpdatedAtBefore = ItemOf(cart, existingVariant).UpdatedAt;

        // Act
        var result = cart.SetItemSuspension(Guid.NewGuid(), SuspensionReason.OutOfStock, suspend, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        ItemOf(cart, existingVariant).SuspensionReasons.Should().ContainSingle();
        ItemOf(cart, existingVariant).UpdatedAt.Should().Be(itemUpdatedAtBefore);
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SetItemSuspension_WhenProductIdIsPassedInsteadOfVariantId_ShouldReturnFalse()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId, 1, Guid.NewGuid()).Build();

        // Act
        var result = cart.SetItemSuspension(productId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        cart.Items.Single().IsAvailable.Should().BeTrue();
    }

    [Fact]
    public void SetItemSuspension_WhenSuspendingWithNewReason_ShouldReturnTrueAndSuspendItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();

        // Act
        var result = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        var item = ItemOf(cart, variantId);
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.UpdatedAt.Should().Be(Now);
        item.Quantity.Should().Be(Qty.Of(2));
    }

    [Fact]
    public void SetItemSuspension_WhenSuspending_ShouldSetCartUpdatedAtAndIncrementVersion()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 1, variantId).Build();
        var versionBefore = cart.Version;

        // Act
        cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void SetItemSuspension_WhenSuspending_ShouldRaiseSingleItemSuspendedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 1, variantId)
            .Build();

        // Act
        cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemSuspendedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void SetItemSuspension_WhenItemSuspendedWithAnotherReason_ShouldAddSecondReason()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 1, variantId)
            .Build();

        // Act
        var result = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        ItemOf(cart, variantId).SuspensionReasons.Should()
            .BeEquivalentTo([SuspensionReason.MarketUnavailable, SuspensionReason.OutOfStock]);
    }

    [Fact]
    public void SetItemSuspension_WhenSuspendingWithExistingReason_ShouldReturnFalseAndNotChangeCart()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock, quantity: 1, variantId)
            .Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;
        var itemUpdatedAtBefore = ItemOf(cart, variantId).UpdatedAt;

        // Act
        var result = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        ItemOf(cart, variantId).SuspensionReasons.Should().ContainSingle();
        ItemOf(cart, variantId).UpdatedAt.Should().Be(itemUpdatedAtBefore);
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SetItemSuspension_WhenRestoringExistingReason_ShouldReturnTrueAndRestoreItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock, quantity: 2, variantId)
            .Build();

        // Act
        var result = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: false, Now);

        // Assert
        var item = ItemOf(cart, variantId);
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
        item.UpdatedAt.Should().Be(Now);
        item.Quantity.Should().Be(Qty.Of(2));
    }

    [Fact]
    public void SetItemSuspension_WhenRestoring_ShouldSetCartUpdatedAtAndIncrementVersion()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock, quantity: 1, variantId)
            .Build();
        var versionBefore = cart.Version;

        // Act
        cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: false, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void SetItemSuspension_WhenRestoring_ShouldRaiseSingleItemRestoredEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock, quantity: 1, variantId)
            .Build();

        // Act
        cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: false, Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemRestoredDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void SetItemSuspension_WhenRestoringReasonThatItemDoesNotHave_ShouldReturnFalseAndNotChangeCart()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 1, variantId)
            .Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: false, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        ItemOf(cart, variantId).SuspensionReasons.Should().ContainSingle()
            .Which.Should().Be(SuspensionReason.MarketUnavailable);
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SetItemSuspension_WhenRestoringItemThatIsNotSuspended_ShouldReturnFalseAndNotChangeCart()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 1, variantId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: false, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        ItemOf(cart, variantId).IsAvailable.Should().BeTrue();
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void SetItemSuspension_WhenRestoringOneOfTwoReasons_ShouldReturnTrueAndKeepItemUnavailable()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 1, variantId)
            .Build();
        ItemOf(cart, variantId).Suspend(SuspensionReason.OutOfStock, Now.AddMinutes(-1));

        // Act
        var result = cart.SetItemSuspension(variantId, SuspensionReason.MarketUnavailable, suspend: false, Now);

        // Assert
        var item = ItemOf(cart, variantId);
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.IsAvailable.Should().BeFalse();
        cart.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<CartItemRestoredDomainEvent>();
    }

    [Fact]
    public void SetItemSuspension_ShouldChangeOnlyRequestedItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var targetVariant = Guid.NewGuid();
        var otherVariant = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItem(productId, 1, targetVariant)
            .WithItem(productId, 1, otherVariant)
            .Build();
        var otherUpdatedAtBefore = ItemOf(cart, otherVariant).UpdatedAt;

        // Act
        cart.SetItemSuspension(targetVariant, SuspensionReason.OutOfStock, suspend: true, Now);

        // Assert
        using var _ = new AssertionScope();
        ItemOf(cart, targetVariant).IsAvailable.Should().BeFalse();
        ItemOf(cart, otherVariant).IsAvailable.Should().BeTrue();
        ItemOf(cart, otherVariant).UpdatedAt.Should().Be(otherUpdatedAtBefore);
    }

    [Fact]
    public void SetItemSuspension_WhenSuspendedThenRestored_ShouldReturnToAvailableStateAndBumpVersionTwice()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 1, variantId).Build();
        var versionBefore = cart.Version;

        // Act
        var suspended = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: true, Now);
        var restored = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: false, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        suspended.Should().BeTrue();
        restored.Should().BeTrue();
        ItemOf(cart, variantId).IsAvailable.Should().BeTrue();
        cart.Version.Should().Be(versionBefore + 2);
        cart.UpdatedAt.Should().Be(Now.AddMinutes(1));
        cart.DomainEvents.Select(e => e.GetType()).Should().Equal(
            typeof(CartItemSuspendedDomainEvent),
            typeof(CartItemRestoredDomainEvent));
    }

    [Fact]
    public void SetItemSuspension_CalledTwiceWithSameArguments_ShouldApplyOnlyFirstCall()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 1, variantId).Build();
        var versionBefore = cart.Version;

        // Act
        var first = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: true, Now);
        var second = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: true, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        first.Should().BeTrue();
        second.Should().BeFalse();
        cart.Version.Should().Be(versionBefore + 1);
        cart.UpdatedAt.Should().Be(Now);
        cart.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void SetItemSuspension_WhenSuspendedItemIsRemovedByRemoveUnavailable_ShouldReturnFalseOnRestore()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 1, variantId).Build();
        cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: true, Now);
        cart.RemoveUnavailable(Now.AddMinutes(1));
        cart.ClearDomainEvents();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = cart.SetItemSuspension(variantId, SuspensionReason.OutOfStock, suspend: false, Now.AddMinutes(2));

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        AssertCartUnchanged(cart, versionBefore, updatedAtBefore);
    }
}
