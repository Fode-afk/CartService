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

public class AddItemTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    private static CartBuilder CartIn(Market market) =>
        new CartBuilder().WithMarket(market).WithoutDomainEvents();

    private static CartItem ItemOf(Cart cart, Guid variantId) =>
        cart.Items.Single(i => i.VariantId == variantId);

    private static Result AddItem(
        Cart cart,
        Guid variantId,
        int quantity = 1,
        int available = 10,
        Market[]? availableMarkets = null,
        Guid? productId = null,
        Guid? vendorId = null) =>
        cart.AddItem(
            variantId,
            productId ?? Guid.NewGuid(),
            availableMarkets ?? [cart.Market],
            vendorId ?? Guid.NewGuid(),
            Qty.Of(quantity),
            Qty.Of(available),
            Now);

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
    public void AddItem_WhenItemIsNew_ShouldReturnSuccessAndAddItemFromArguments()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var vendorId = Guid.NewGuid();

        // Act
        var result = AddItem(cart, variantId, quantity: 3, productId: productId, vendorId: vendorId);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();

        var item = cart.Items.Should().ContainSingle().Subject;
        item.VariantId.Should().Be(variantId);
        item.ProductId.Should().Be(productId);
        item.VendorId.Should().Be(vendorId);
        item.Quantity.Should().Be(Qty.Of(3));
        item.AddedAt.Should().Be(Now);
        item.IsAvailable.Should().BeTrue();
        cart.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void AddItem_WhenItemIsNew_ShouldSetUpdatedAtAndIncrementVersion()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        AddItem(cart, Guid.NewGuid());

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(1);
    }

    [Fact]
    public void AddItem_WhenItemIsNew_ShouldRaiseSingleCartItemAddedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithBuyerId(buyerId).Build();

        // Act
        AddItem(cart, Guid.NewGuid());

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemAddedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void AddItem_WhenQuantityEqualsAvailable_ShouldReturnSuccess()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        var variantId = Guid.NewGuid();

        // Act
        var result = AddItem(cart, variantId, quantity: 5, available: 5);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(5));
    }

    [Fact]
    public void AddItem_WhenAvailableMarketsContainCartMarketAmongOthers_ShouldReturnSuccess()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        var result = AddItem(cart, Guid.NewGuid(), availableMarkets: [Market.BY, Market.DE, Market.FR]);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void AddItem_WhenTwoDifferentVariantsOfSameProduct_ShouldAddBothAsSeparateItems()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        var productId = Guid.NewGuid();

        // Act
        AddItem(cart, Guid.NewGuid(), productId: productId);
        AddItem(cart, Guid.NewGuid(), productId: productId);

        // Assert
        cart.Items.Should().HaveCount(2);
    }

    [Fact]
    public void AddItem_WhenProductIsNotAvailableInCartMarket_ShouldReturnNotAvailableInMarketError()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = AddItem(cart, Guid.NewGuid(), availableMarkets: [Market.BY, Market.FR]);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartErrors.NotAvailableInMarket());
        AssertCartUnchanged(cart, 0, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void AddItem_WhenAvailableMarketsAreEmpty_ShouldReturnNotAvailableInMarketError()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();

        // Act
        var result = AddItem(cart, Guid.NewGuid(), availableMarkets: []);

        // Assert
        result.Error.Should().Be(CartErrors.NotAvailableInMarket());
    }

    [Fact]
    public void AddItem_WhenCartIsFull_ShouldReturnDistinctItemsLimitReachedError()
    {
        // Arrange
        var cart = CartIn(Market.DE).WithItems(Cart.MaxDistinctItems).Build();
        var itemsBefore = cart.Items.Count;
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = AddItem(cart, Guid.NewGuid());

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartErrors.DistinctItemsLimitReached(Cart.MaxDistinctItems));
        AssertCartUnchanged(cart, itemsBefore, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void AddItem_WhenOneSlotIsLeft_ShouldReturnSuccessAndFillCart()
    {
        // Arrange
        var cart = CartIn(Market.DE).WithItems(Cart.MaxDistinctItems - 1).Build();

        // Act
        var result = AddItem(cart, Guid.NewGuid());

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().HaveCount(Cart.MaxDistinctItems);
    }

    [Fact]
    public void AddItem_WhenQuantityIsZero_ShouldReturnInvalidQuantityErrorAndNotChangeCart()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = AddItem(cart, Guid.NewGuid(), quantity: 0);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.InvalidQuantity());
        AssertCartUnchanged(cart, 0, versionBefore, updatedAtBefore);
    }

    [Theory]
    [InlineData(6, 5)]
    [InlineData(1, 0)]
    public void AddItem_WhenQuantityExceedsAvailable_ShouldReturnMaxQuantityReachedErrorAndNotChangeCart(
        int quantity, int available)
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = AddItem(cart, Guid.NewGuid(), quantity, available);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.MaxQuantityReached(Qty.Of(available)));
        AssertCartUnchanged(cart, 0, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void AddItem_WhenNotAvailableInMarketAndCartIsFull_ShouldReturnNotAvailableInMarketFirst()
    {
        // Arrange
        var cart = CartIn(Market.DE).WithItems(Cart.MaxDistinctItems).Build();

        // Act
        var result = AddItem(cart, Guid.NewGuid(), availableMarkets: [Market.BY]);

        // Assert
        result.Error.Should().Be(CartErrors.NotAvailableInMarket());
    }

    [Fact]
    public void AddItem_WhenCartIsFullAndQuantityIsInvalid_ShouldReturnDistinctItemsLimitReachedFirst()
    {
        // Arrange
        var cart = CartIn(Market.DE).WithItems(Cart.MaxDistinctItems).Build();

        // Act
        var result = AddItem(cart, Guid.NewGuid(), quantity: 0);

        // Assert
        result.Error.Should().Be(CartErrors.DistinctItemsLimitReached(Cart.MaxDistinctItems));
    }

    [Theory]
    [InlineData(2, 3, 10, 5)]
    [InlineData(2, 3, 5, 5)]
    public void AddItem_WhenItemAlreadyInCart_ShouldIncreaseQuantityInsteadOfAddingNewItem(
        int existing, int delta, int available, int expected)
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), existing, variantId).Build();

        // Act
        var result = AddItem(cart, variantId, delta, available);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().ContainSingle();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(expected));
        ItemOf(cart, variantId).UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void AddItem_WhenItemAlreadyInCart_ShouldSetUpdatedAtAndIncrementVersion()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();
        var versionBefore = cart.Version;

        // Act
        AddItem(cart, variantId);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void AddItem_WhenItemAlreadyInCart_ShouldRaiseSingleQuantityChangedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 2, variantId)
            .Build();

        // Act
        AddItem(cart, variantId);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartItemQuantityChangedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void AddItem_WhenItemAlreadyInCartAndCartIsFull_ShouldStillIncreaseQuantity()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithItems(Cart.MaxDistinctItems - 1)
            .WithItem(Guid.NewGuid(), 2, variantId)
            .Build();

        // Act
        var result = AddItem(cart, variantId, quantity: 3);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Items.Should().HaveCount(Cart.MaxDistinctItems);
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(5));
    }

    [Fact]
    public void AddItem_WhenItemAlreadyInCartAndMarketsDoNotContainCartMarket_ShouldStillIncreaseQuantity()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();

        // Act
        var result = AddItem(cart, variantId, quantity: 1, availableMarkets: [Market.BY]);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(3));
    }

    [Fact]
    public void AddItem_WhenExistingItemIsSuspended_ShouldReturnUnavailableErrorAndNotChangeCart()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 2, variantId)
            .Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = AddItem(cart, variantId);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.Unavailable());
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(2));
        AssertCartUnchanged(cart, 1, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void AddItem_WhenExistingItemAndQuantityIsZero_ShouldReturnInvalidQuantityErrorAndNotChangeCart()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), 2, variantId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = AddItem(cart, variantId, quantity: 0);

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.InvalidQuantity());
        AssertCartUnchanged(cart, 1, versionBefore, updatedAtBefore);
    }

    [Theory]
    [InlineData(2, 4, 5)]
    [InlineData(5, 1, 5)]
    public void AddItem_WhenSumExceedsAvailable_ShouldReturnMaxQuantityReachedErrorAndNotChangeCart(
        int existing, int delta, int available)
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartIn(Market.DE).WithItem(Guid.NewGuid(), existing, variantId).Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = AddItem(cart, variantId, delta, available);

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.MaxQuantityReached(Qty.Of(available)));
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(existing));
        AssertCartUnchanged(cart, 1, versionBefore, updatedAtBefore);
    }

    [Fact]
    public void AddItem_CalledTwiceForSameVariant_ShouldAddThenIncreaseAndBumpVersionTwice()
    {
        // Arrange
        var cart = CartIn(Market.DE).Build();
        var variantId = Guid.NewGuid();

        // Act
        AddItem(cart, variantId, quantity: 2);
        AddItem(cart, variantId, quantity: 3);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().ContainSingle();
        ItemOf(cart, variantId).Quantity.Should().Be(Qty.Of(5));
        cart.Version.Should().Be(2);
        cart.DomainEvents.Select(e => e.GetType()).Should().Equal(
            typeof(CartItemAddedDomainEvent),
            typeof(CartItemQuantityChangedDomainEvent));
    }
}