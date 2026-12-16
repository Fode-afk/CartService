using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class RemoveUnavailableTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    private static CartBuilder CartIn(Market market) =>
        new CartBuilder().WithMarket(market).WithoutDomainEvents();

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
    public void RemoveUnavailable_WhenCartIsEmpty_ShouldNotChangeCart()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.RemoveUnavailable(Now);

        // Assert
        AssertCartUnchanged(cart, 0, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void RemoveUnavailable_WhenAllItemsAreAvailable_ShouldNotChangeCart()
    {
        // Arrange
        var cart = CartIn(Market.DE).WithItems(3).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.RemoveUnavailable(Now);

        // Assert
        AssertCartUnchanged(cart, 3, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void RemoveUnavailable_WhenSomeItemsAreSuspended_ShouldRemoveOnlyUnavailableItems()
    {
        // Arrange
        var availableVariantA = Guid.NewGuid();
        var availableVariantB = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItem(Guid.NewGuid(), 2, availableVariantA)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .WithItem(Guid.NewGuid(), 4, availableVariantB)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock)
            .Build();

        // Act
        cart.RemoveUnavailable(Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Select(i => i.VariantId).Should()
            .BeEquivalentTo([availableVariantA, availableVariantB]);
        cart.Items.Should().OnlyContain(i => i.IsAvailable);
    }

    [Fact]
    public void RemoveUnavailable_WhenAllItemsAreSuspended_ShouldMakeCartEmpty()
    {
        // Arrange
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock)
            .Build();

        // Act
        cart.RemoveUnavailable(Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().BeEmpty();
        cart.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void RemoveUnavailable_WhenItemHasSeveralReasons_ShouldRemoveIt()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable, variantId: variantId)
            .Build();
        cart.Items.Single().Suspend(SuspensionReason.OutOfStock, Now.AddMinutes(-1));

        // Act
        cart.RemoveUnavailable(Now);

        // Assert
        cart.Items.Should().BeEmpty();
    }

    [Fact]
    public void RemoveUnavailable_WhenItemWasRestoredBefore_ShouldKeepIt()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, variantId: variantId)
            .Build();
        cart.Items.Single().TryRestore(SuspensionReason.MarketUnavailable, Now.AddMinutes(-1));

        // Act
        cart.RemoveUnavailable(Now);

        // Assert
        cart.Items.Should().ContainSingle().Which.VariantId.Should().Be(variantId);
    }

    [Fact]
    public void RemoveUnavailable_ShouldNotChangeRemainingItems()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItem(Guid.NewGuid(), 3, variantId)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .Build();
        var itemUpdatedAtBefore = cart.Items.Single(i => i.VariantId == variantId).UpdatedAt;

        // Act
        cart.RemoveUnavailable(Now);

        // Assert
        var item = cart.Items.Single();
        using var _ = new AssertionScope();
        item.Quantity.Should().Be(Qty.Of(3));
        item.UpdatedAt.Should().Be(itemUpdatedAtBefore);
    }

    [Fact]
    public void RemoveUnavailable_WhenItemsRemoved_ShouldSetUpdatedAtAndIncrementVersionOnce()
    {
        // Arrange
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock)
            .Build();
        var versionBefore = cart.Version;

        // Act
        cart.RemoveUnavailable(Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void RemoveUnavailable_WhenItemsRemoved_ShouldRaiseSingleEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock)
            .Build();

        // Act
        cart.RemoveUnavailable(Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemsRemovedUnavailableDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void RemoveUnavailable_CalledTwice_ShouldApplyOnlyFirstCall()
    {
        // Arrange
        var cart = CartIn(Market.DE)
            .WithItem(Guid.NewGuid())
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .Build();
        var versionBefore = cart.Version;

        // Act
        cart.RemoveUnavailable(Now);
        cart.RemoveUnavailable(Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().ContainSingle();
        cart.Version.Should().Be(versionBefore + 1);
        cart.UpdatedAt.Should().Be(Now);
        cart.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void RemoveUnavailable_AfterMarketChangeSuspendedItem_ShouldRemoveIt()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(productId).Build();
        cart.UpdateMarket(
            Market.BY,
            ProductMarketMap.Of((productId, [Market.DE])),
            SuspensionReason.MarketUnavailable,
            Now);
        cart.ClearDomainEvents();

        // Act
        cart.RemoveUnavailable(Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().BeEmpty();
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemsRemovedUnavailableDomainEvent>();
    }
}