using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class RemoveItemTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    private static CartBuilder CartIn(Market market) =>
        new CartBuilder().WithMarket(market).WithoutDomainEvents();

    private static CartItem ItemOf(Cart cart, Guid variantId) =>
        cart.Items.Single(i => i.VariantId == variantId);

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
    public void RemoveItem_WhenCartIsEmpty_ShouldReturnNotFoundErrorAndNotChangeCart()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = cart.RemoveItem(Guid.NewGuid(), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.NotFound());
        AssertCartUnchanged(cart, 0, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void RemoveItem_WhenVariantIsNotInCart_ShouldReturnNotFoundErrorAndKeepOtherItems()
    {
        // Arrange
        var existingVariant = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, existingVariant).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = cart.RemoveItem(Guid.NewGuid(), Now);

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.NotFound());
        ItemOf(cart, existingVariant).Quantity.Should().Be(Qty.Of(2));
        AssertCartUnchanged(cart, 1, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void RemoveItem_WhenProductIdIsPassedInsteadOfVariantId_ShouldReturnNotFoundError()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId, 2, Guid.NewGuid()).Build();

        // Act
        var result = cart.RemoveItem(productId, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.NotFound());
        cart.Items.Should().ContainSingle();
    }

    [Fact]
    public void RemoveItem_WhenItemExists_ShouldReturnSuccessAndRemoveOnlyThatItem()
    {
        // Arrange
        var removedVariant = Guid.NewGuid();
        var keptVariant = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItem(Guid.NewGuid(), 2, removedVariant)
            .WithItem(Guid.NewGuid(), 4, keptVariant)
            .Build();

        // Act
        var result = cart.RemoveItem(removedVariant, Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().ContainSingle().Which.VariantId.Should().Be(keptVariant);
        ItemOf(cart, keptVariant).Quantity.Should().Be(Qty.Of(4));
    }

    [Fact]
    public void RemoveItem_WhenLastItemIsRemoved_ShouldMakeCartEmpty()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();

        // Act
        cart.RemoveItem(variantId, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().BeEmpty();
        cart.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void RemoveItem_WhenItemIsSuspended_ShouldReturnSuccessAndRemoveIt()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 2, variantId)
            .Build();

        // Act
        var result = cart.RemoveItem(variantId, Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().BeEmpty();
    }

    [Fact]
    public void RemoveItem_WhenItemIsRemoved_ShouldSetUpdatedAtAndIncrementVersionOnce()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();
        var versionBefore = cart.Version;

        // Act
        cart.RemoveItem(variantId, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void RemoveItem_WhenItemIsRemoved_ShouldRaiseSingleCartItemRemovedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 2, variantId)
            .Build();

        // Act
        cart.RemoveItem(variantId, Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemRemovedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void RemoveItem_CalledTwiceForSameVariant_ShouldSucceedFirstAndReturnNotFoundSecond()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();
        var versionBefore = cart.Version;

        // Act
        var first = cart.RemoveItem(variantId, Now);
        var second = cart.RemoveItem(variantId, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        first.IsSuccess.Should().BeTrue();
        second.IsFailure.Should().BeTrue();
        second.Error.Should().Be(CartItemErrors.NotFound());
        cart.Version.Should().Be(versionBefore + 1);
        cart.UpdatedAt.Should().Be(Now);
        cart.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void RemoveItem_WhenCartWasFullAndItemRemoved_ShouldAllowAddingNewItemAgain()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItems(Cart.MaxDistinctItems - 1)
            .WithItem(Guid.NewGuid(), 1, variantId)
            .Build();
        cart.RemoveItem(variantId, Now);

        // Act
        var result = cart.AddItem(
            Guid.NewGuid(), Guid.NewGuid(), [Market.DE], Guid.NewGuid(), Qty.Of(1), Qty.Of(10), Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().HaveCount(Cart.MaxDistinctItems);
    }
}