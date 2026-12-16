using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class ClearTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    private static CartBuilder CartIn(Market market) =>
        new CartBuilder().WithMarket(market).WithoutDomainEvents();

    [Fact]
    public void Clear_WhenCartIsEmpty_ShouldNotChangeStateOrRaiseEvents()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        cart.Clear(Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Version.Should().Be(0);
        cart.UpdatedAt.Should().BeNull();
        cart.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Clear_WhenCartBecameEmptyAfterRemovingItem_ShouldNotChangeStateOrRaiseEvents()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 1, variantId).Build();
        cart.RemoveItem(variantId, Now);
        cart.ClearDomainEvents();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.Clear(Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        cart.Version.Should().Be(versionBefore);
        cart.UpdatedAt.Should().Be(updatedAtBefore);
        cart.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Clear_WhenCartHasItems_ShouldRemoveAllItems()
    {
        // Arrange
        var cart = CartIn(Market.DE).WithItems(3).Build();

        // Act
        cart.Clear(Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().BeEmpty();
        cart.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Clear_WhenCartHasSuspendedItems_ShouldRemoveThemToo()
    {
        // Arrange
        var cart = CartIn(Market.DE)
            .WithItem(Guid.NewGuid())
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .Build();

        // Act
        cart.Clear(Now);

        // Assert
        cart.Items.Should().BeEmpty();
    }

    [Fact]
    public void Clear_WhenCartIsFull_ShouldRemoveAllItems()
    {
        // Arrange
        var cart = CartIn(Market.DE).WithItems(Cart.MaxDistinctItems).Build();

        // Act
        cart.Clear(Now);

        // Assert
        cart.Items.Should().BeEmpty();
    }

    [Fact]
    public void Clear_WhenCartHasItems_ShouldSetUpdatedAtAndIncrementVersionOnce()
    {
        // Arrange
        var cart = CartIn(Market.DE).WithItems(3).Build();
        var versionBefore = cart.Version;

        // Act
        cart.Clear(Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void Clear_WhenCartHasItems_ShouldRaiseSingleCartClearedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithBuyerId(buyerId).WithItems(3).Build();

        // Act
        cart.Clear(Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartClearedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void Clear_ShouldNotChangeCartIdentityAndMarket()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var cart = CartIn(Market.BY).WithBuyerId(buyerId).Anonymous().WithItems(2).Build();
        var idBefore = cart.Id;
        var createdAtBefore = cart.CreatedAt;

        // Act
        cart.Clear(Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Id.Should().Be(idBefore);
        cart.BuyerId.Should().Be(buyerId);
        cart.Market.Should().Be(Market.BY);
        cart.IsAnonymous.Should().BeTrue();
        cart.CreatedAt.Should().Be(createdAtBefore);
    }

    [Fact]
    public void Clear_CalledTwice_ShouldApplyOnlyFirstCall()
    {
        // Arrange
        var cart = CartIn(Market.DE).WithItems(2).Build();
        var versionBefore = cart.Version;

        // Act
        cart.Clear(Now);
        cart.Clear(Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        cart.Version.Should().Be(versionBefore + 1);
        cart.UpdatedAt.Should().Be(Now);
        cart.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void Clear_ThenAddItem_ShouldAllowAddingItemsAgain()
    {
        // Arrange
        var cart = CartIn(Market.DE).WithItems(Cart.MaxDistinctItems).Build();
        cart.Clear(Now);

        // Act
        var result = cart.AddItem(
            Guid.NewGuid(), Guid.NewGuid(), [Market.DE], Guid.NewGuid(),
            Qty.Of(1), Qty.Of(10), Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().ContainSingle();
    }
}