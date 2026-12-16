using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class ChangeQuantityTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    private static CartBuilder CartIn(Market market) =>
        new CartBuilder().WithMarket(market).WithoutDomainEvents();

    private static CartItem ItemOf(Cart cart, Guid variantId) =>
        cart.Items.Single(i => i.VariantId == variantId);

    private static Result ChangeQuantity(Cart cart, Guid variantId, int quantity, int available = 10) =>
        cart.ChangeQuantity(variantId, Qty.Of(quantity), Qty.Of(available), Now);

    private static void AssertCartUnchanged(
        Cart cart, int itemsCountBefore, long versionBefore, DateTimeOffset? updatedAtBefore)
    {
        using var _ = new AssertionScope();
        cart.Items.Should().HaveCount(itemsCountBefore);
        cart.Version.Should().Be(versionBefore);
        cart.UpdatedAt.Should().Be(updatedAtBefore);
        cart.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ChangeQuantity_WhenCartIsEmpty_ShouldReturnNotFoundErrorAndNotChangeCart()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = ChangeQuantity(cart, Guid.NewGuid(), 3);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.NotFound());
        AssertCartUnchanged(cart, 0, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void ChangeQuantity_WhenVariantIsNotInCart_ShouldReturnNotFoundErrorAndNotTouchOtherItems()
    {
        // Arrange
        var existingVariant = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, existingVariant).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = ChangeQuantity(cart, Guid.NewGuid(), 3);

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.NotFound());
        ItemOf(cart, existingVariant).Quantity.Should().Be(Qty.Of(2));
        AssertCartUnchanged(cart, 1, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void ChangeQuantity_WhenVariantIsNotInCartAndQuantityIsZero_ShouldReturnNotFoundError()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        var result = ChangeQuantity(cart, Guid.NewGuid(), 0);

        // Assert
        result.Error.Should().Be(CartItemErrors.NotFound());
    }

    [Fact]
    public void ChangeQuantity_WhenQuantityIsZero_ShouldReturnSuccessAndRemoveOnlyThatItem()
    {
        // Arrange
        var removedVariant = Guid.NewGuid();
        var keptVariant = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItem(Guid.NewGuid(), 2, removedVariant)
            .WithItem(Guid.NewGuid(), 4, keptVariant)
            .Build();

        // Act
        var result = ChangeQuantity(cart, removedVariant, 0);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().ContainSingle().Which.VariantId.Should().Be(keptVariant);
        ItemOf(cart, keptVariant).Quantity.Should().Be(Qty.Of(4));
    }

    [Fact]
    public void ChangeQuantity_WhenLastItemIsRemoved_ShouldMakeCartEmpty()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();

        // Act
        ChangeQuantity(cart, variantId, 0);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().BeEmpty();
        cart.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void ChangeQuantity_WhenItemIsRemoved_ShouldSetUpdatedAtAndIncrementVersion()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();
        var versionBefore = cart.Version;

        // Act
        ChangeQuantity(cart, variantId, 0);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void ChangeQuantity_WhenItemIsRemoved_ShouldRaiseSingleCartItemRemovedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 2, variantId)
            .Build();

        // Act
        ChangeQuantity(cart, variantId, 0);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemRemovedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void ChangeQuantity_WhenSuspendedItemIsRemoved_ShouldReturnSuccess()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 2, variantId)
            .Build();

        // Act
        var result = ChangeQuantity(cart, variantId, 0);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().BeEmpty();
    }

    [Fact]
    public void ChangeQuantity_WhenItemIsRemovedAndNothingIsAvailable_ShouldReturnSuccess()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();

        // Act
        var result = ChangeQuantity(cart, variantId, 0, available: 0);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().BeEmpty();
    }

    [Theory]
    [InlineData(2, 5, 10)]
    [InlineData(5, 2, 10)]
    [InlineData(2, 5, 5)] 
    [InlineData(5, 3, 3)]
    public void ChangeQuantity_WithDifferentValidQuantity_ShouldReturnSuccessAndReplaceQuantity(
        int current, int target, int available)
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), current, variantId).Build();

        // Act
        var result = ChangeQuantity(cart, variantId, target, available);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().ContainSingle();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(target));
        ItemOf(cart, variantId).UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void ChangeQuantity_WithDifferentValidQuantity_ShouldSetCartUpdatedAtAndIncrementVersion()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();
        var versionBefore = cart.Version;

        // Act
        ChangeQuantity(cart, variantId, 3);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void ChangeQuantity_WithDifferentValidQuantity_ShouldRaiseSingleQuantityChangedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 2, variantId)
            .Build();

        // Act
        ChangeQuantity(cart, variantId, 3);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemQuantityChangedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void ChangeQuantity_ShouldChangeOnlyRequestedItem()
    {
        // Arrange
        var targetVariant = Guid.NewGuid();
        var otherVariant = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItem(Guid.NewGuid(), 2, targetVariant)
            .WithItem(Guid.NewGuid(), 4, otherVariant)
            .Build();
        var otherUpdatedAtBefore = ItemOf(cart, otherVariant).UpdatedAt;

        // Act
        ChangeQuantity(cart, targetVariant, 7);

        // Assert
        using var _ = new AssertionScope();
        ItemOf(cart, targetVariant).Quantity.Should().Be(Qty.Of(7));
        ItemOf(cart, otherVariant).Quantity.Should().Be(Qty.Of(4));
        ItemOf(cart, otherVariant).UpdatedAt.Should().Be(otherUpdatedAtBefore);
    }

    [Fact]
    public void ChangeQuantity_WhenItemIsSuspended_ShouldReturnUnavailableErrorAndNotChangeCart()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 2, variantId)
            .Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = ChangeQuantity(cart, variantId, 3);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.Unavailable());
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(2));
        AssertCartUnchanged(cart, 1, versionBefore, updatedAtBefore);
    }

    [Theory]
    [InlineData(2, 6, 5)]
    [InlineData(5, 6, 5)]
    [InlineData(1, 2, 0)]
    public void ChangeQuantity_WhenQuantityExceedsAvailable_ShouldReturnMaxQuantityReachedErrorAndNotChangeCart(
        int current, int target, int available)
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), current, variantId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = ChangeQuantity(cart, variantId, target, available);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.MaxQuantityReached(Qty.Of(available)));
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(current));
        AssertCartUnchanged(cart, 1, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void ChangeQuantity_WhenSuspendedItemAndQuantityIsZero_ShouldRemoveInsteadOfReturningUnavailable()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock, quantity: 2, variantId)
            .Build();

        // Act
        var result = ChangeQuantity(cart, variantId, 0);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void ChangeQuantity_WhenQuantityIsTheSame_ShouldReturnSuccessAndLeaveItemUntouched()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 3, variantId).Build();
        var itemUpdatedAtBefore = ItemOf(cart, variantId).UpdatedAt;

        // Act
        var result = ChangeQuantity(cart, variantId, 3);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(3));
        ItemOf(cart, variantId).UpdatedAt.Should().Be(itemUpdatedAtBefore);
    }

    [Fact]
    public void ChangeQuantity_WhenQuantityIsTheSame_ShouldNotChangeCartStateOrRaiseEvents()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 3, variantId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = ChangeQuantity(cart, variantId, 3);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(3));
        AssertCartUnchanged(cart, 1, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void ChangeQuantity_WhenQuantityIsTheSameAndItemIsSuspended_ShouldReturnSuccessAndNotChangeCart()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 3, variantId)
            .Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = ChangeQuantity(cart, variantId, 3);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        AssertCartUnchanged(cart, 1, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void ChangeQuantity_WhenQuantityIsTheSameAndExceedsAvailable_ShouldReturnSuccessAndNotChangeCart()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 5, variantId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = ChangeQuantity(cart, variantId, 5, available: 2);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        AssertCartUnchanged(cart, 1, versionBefore, updatedAtBefore);
    }
}