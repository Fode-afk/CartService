using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class MergeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    private static CartBuilder UserCart() =>
        new CartBuilder().WithMarket(Market.DE).WithoutDomainEvents();

    private static IReadOnlyCollection<CartItem> Guest(
        Guid productId, Guid variantId, int quantity, Guid? vendorId = null) =>
        new CartBuilder().Anonymous().WithItem(productId, quantity, variantId, vendorId).Build().Items;

    private static CartItem ItemOf(Cart cart, Guid variantId) =>
        cart.Items.Single(i => i.VariantId == variantId);

    private static void AssertNothingChanged(Cart cart, long versionBefore, DateTimeOffset? updatedAtBefore)
    {
        using var _ = new AssertionScope();
        cart.Version.Should().Be(versionBefore);
        cart.UpdatedAt.Should().Be(updatedAtBefore);
        cart.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Merge_WhenGuestItemIsNew_ShouldAddItemCopiedFromGuestItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var vendorId = Guid.NewGuid();
        var cart = UserCart().Build();
        var guestItems = Guest(productId, variantId, quantity: 3, vendorId);

        // Act
        cart.Merge(
            guestItems,
            AvailableQuantities.Of((variantId, 10)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        var item = cart.Items.Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        item.VariantId.Should().Be(variantId);
        item.ProductId.Should().Be(productId);
        item.VendorId.Should().Be(vendorId);
        item.Quantity.Should().Be(Qty.Of(3));
        item.AddedAt.Should().Be(Now);
        item.UpdatedAt.Should().BeNull();
        item.IsAvailable.Should().BeTrue();
        item.Id.Should().NotBe(guestItems.Single().Id);
    }

    [Theory]
    [InlineData(5, 10, 5)]
    [InlineData(5, 5, 5)]
    [InlineData(5, 3, 3)]
    public void Merge_WhenGuestItemIsNew_ShouldAddItemWithQuantityCappedAtAvailable(
        int guestQuantity, int available, int expected)
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().Build();

        // Act
        cart.Merge(
            Guest(productId, variantId, guestQuantity),
            AvailableQuantities.Of((variantId, available)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(expected));
    }

    [Fact]
    public void Merge_WhenNothingIsAvailableForNewItem_ShouldSkipIt()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.Merge(
            Guest(productId, variantId, 2),
            AvailableQuantities.Of((variantId, 0)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        cart.Items.Should().BeEmpty();
        AssertNothingChanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void Merge_WhenGuestItemIsSuspended_ShouldAddItemAsAvailable()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().Build();
        var guestItems = new CartBuilder()
            .Anonymous()
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable, quantity: 2, variantId)
            .Build().Items;

        // Act
        cart.Merge(
            guestItems,
            AvailableQuantities.Of((variantId, 10)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        ItemOf(cart, variantId).IsAvailable.Should().BeTrue();
        ItemOf(cart, variantId).SuspensionReasons.Should().BeEmpty();
    }

    [Theory]
    [InlineData(2, 3, 10, 5)]
    [InlineData(2, 3, 5, 5)]
    [InlineData(2, 3, 4, 4)]
    public void Merge_WhenItemAlreadyInCart_ShouldSetSumCappedAtAvailable(
        int existing, int guest, int available, int expected)
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().WithItem(productId, existing, variantId).Build();

        // Act
        cart.Merge(
            Guest(productId, variantId, guest),
            AvailableQuantities.Of((variantId, available)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().ContainSingle();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(expected));
        ItemOf(cart, variantId).UpdatedAt.Should().Be(Now);
    }

    [Theory]
    [InlineData(5, 1, 3)]
    [InlineData(5, 1, 0)]
    [InlineData(5, 3, 4)] 
    public void Merge_WhenExistingQuantityIsAboveAvailable_ShouldNotReduceItAndNotChangeAnything(
        int existing, int guest, int available)
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().WithItem(productId, existing, variantId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;
        var itemUpdatedAtBefore = ItemOf(cart, variantId).UpdatedAt;

        // Act
        cart.Merge(
            Guest(productId, variantId, guest),
            AvailableQuantities.Of((variantId, available)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(existing));
        ItemOf(cart, variantId).UpdatedAt.Should().Be(itemUpdatedAtBefore);
        AssertNothingChanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void Merge_WhenExistingItemIsSuspended_ShouldNotChangeAnything()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart()
            .WithSuspendedItem(productId, SuspensionReason.MarketUnavailable, quantity: 2, variantId)
            .Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;
        var itemUpdatedAtBefore = ItemOf(cart, variantId).UpdatedAt;

        // Act
        cart.Merge(
            Guest(productId, variantId, 3),
            AvailableQuantities.Of((variantId, 10)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(2));
        ItemOf(cart, variantId).UpdatedAt.Should().Be(itemUpdatedAtBefore);
        AssertNothingChanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void Merge_WhenNothingIsAvailableForExistingItem_ShouldNotChangeAnything()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().WithItem(productId, 2, variantId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.Merge(
            Guest(productId, variantId, 1),
            AvailableQuantities.Of((variantId, 0)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(2));
        AssertNothingChanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void Merge_WhenAvailableQuantityIsMissingForVariant_ShouldSkipItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.Merge(
            Guest(productId, variantId, 2),
            AvailableQuantities.Empty,
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        cart.Items.Should().BeEmpty();
        AssertNothingChanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void Merge_WhenProductMarketsAreMissingForProduct_ShouldSkipItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.Merge(
            Guest(productId, variantId, 2),
            AvailableQuantities.Of((variantId, 10)),
            ProductMarketMap.Empty,
            Now);

        // Assert
        cart.Items.Should().BeEmpty();
        AssertNothingChanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void Merge_WhenProductIsNotAvailableInCartMarket_ShouldSkipNewItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.Merge(
            Guest(productId, variantId, 2),
            AvailableQuantities.Of((variantId, 10)),
            ProductMarketMap.Of((productId, [Market.BY, Market.FR])),
            Now);

        // Assert
        cart.Items.Should().BeEmpty();
        AssertNothingChanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void Merge_WhenProductIsNotAvailableInCartMarket_ShouldNotChangeExistingItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().WithItem(productId, 2, variantId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.Merge(
            Guest(productId, variantId, 3),
            AvailableQuantities.Of((variantId, 10)),
            ProductMarketMap.Of((productId, [Market.BY])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(2));
        AssertNothingChanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void Merge_WhenCartIsFull_ShouldNotAddNewItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().WithItems(Cart.MaxDistinctItems).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.Merge(
            Guest(productId, variantId, 1),
            AvailableQuantities.Of((variantId, 10)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().HaveCount(Cart.MaxDistinctItems);
        cart.Items.Should().NotContain(i => i.VariantId == variantId);
        AssertNothingChanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void Merge_WhenCartIsFull_ShouldStillIncreaseExistingItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart()
            .WithItems(Cart.MaxDistinctItems - 1)
            .WithItem(productId, 2, variantId)
            .Build();

        // Act
        cart.Merge(
            Guest(productId, variantId, 3),
            AvailableQuantities.Of((variantId, 10)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().HaveCount(Cart.MaxDistinctItems);
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(5));
    }

    [Fact]
    public void Merge_WhenOnlyOneSlotLeft_ShouldAddFirstGuestItemAndSkipRest()
    {
        // Arrange
        var firstVariant = Guid.NewGuid();
        var firstProduct = Guid.NewGuid();
        var secondVariant = Guid.NewGuid();
        var secondProduct = Guid.NewGuid();
        var cart = UserCart().WithItems(Cart.MaxDistinctItems - 1).Build();

        var guestItems = new CartBuilder().Anonymous()
            .WithItem(firstProduct, 1, firstVariant)
            .WithItem(secondProduct, 1, secondVariant)
            .Build().Items;

        // Act
        cart.Merge(
            guestItems,
            AvailableQuantities.Of((firstVariant, 10), (secondVariant, 10)),
            ProductMarketMap.Of((firstProduct, [Market.DE]), (secondProduct, [Market.DE])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().HaveCount(Cart.MaxDistinctItems);
        cart.Items.Should().Contain(i => i.VariantId == firstVariant);
        cart.Items.Should().NotContain(i => i.VariantId == secondVariant);
    }

    [Fact]
    public void Merge_WhenSomethingChanged_ShouldSetUpdatedAtAndIncrementVersion()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().Build();
        var versionBefore = cart.Version;

        // Act
        cart.Merge(
            Guest(productId, variantId, 1),
            AvailableQuantities.Of((variantId, 10)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void Merge_WhenSomethingChanged_ShouldRaiseSingleCartMergedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var cart = UserCart().WithBuyerId(buyerId).Build();

        // Act
        cart.Merge(
            Guest(productId, variantId, 1),
            AvailableQuantities.Of((variantId, 10)),
            ProductMarketMap.Of((productId, [Market.DE])),
            Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartMergedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void Merge_WhenGuestCartIsEmpty_ShouldNotChangeAnything()
    {
        // Arrange
        var cart = UserCart().WithItem(Guid.NewGuid()).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.Merge([], AvailableQuantities.Empty, ProductMarketMap.Empty, Now);

        // Assert
        AssertNothingChanged(cart, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void Merge_WithMixedGuestItems_ShouldApplyEachRuleAndBumpVersionOnce()
    {
        // Arrange
        var existingVariant = Guid.NewGuid();
        var existingProduct = Guid.NewGuid();
        var newVariant = Guid.NewGuid();
        var newProduct = Guid.NewGuid();
        var skippedVariant = Guid.NewGuid();
        var skippedProduct = Guid.NewGuid();

        var cart = UserCart().WithItem(existingProduct, 2, existingVariant).Build();
        var versionBefore = cart.Version;

        var guestItems = new CartBuilder().Anonymous()
            .WithItem(existingProduct, 3, existingVariant)
            .WithItem(newProduct, 4, newVariant)
            .WithItem(skippedProduct, 1, skippedVariant)
            .Build().Items;

        // Act
        cart.Merge(
            guestItems,
            AvailableQuantities.Of((existingVariant, 10), (newVariant, 10)),
            ProductMarketMap.Of(
                (existingProduct, [Market.DE]),
                (newProduct, [Market.DE]),
                (skippedProduct, [Market.DE])),
            Now);

        // Assert
        using var _ = new AssertionScope();
        ItemOf(cart, existingVariant).Quantity.Should().Be(Qty.Of(5));
        ItemOf(cart, newVariant).Quantity.Should().Be(Qty.Of(4));
        cart.Items.Should().NotContain(i => i.VariantId == skippedVariant);
        cart.Items.Should().HaveCount(2);
        cart.Version.Should().Be(versionBefore + 1);
        cart.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<CartMergedDomainEvent>();
    }
}