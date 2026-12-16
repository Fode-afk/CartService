using CartService.Api.Grpc.Mapping;
using CartService.Application.Dtos;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Api.Grpc.Mapping;

public class CartGrpcMapperTests
{
    private static CartDto CreateCartDto(
        Guid? cartId = null,
        Guid? buyerId = null,
        string market = "BY",
        bool isAnonymous = false,
        bool isEmpty = false,
        List<CartItemDto>? items = null)
    {
        return new CartDto(
            cartId ?? Guid.NewGuid(),
            buyerId ?? Guid.NewGuid(),
            market,
            isAnonymous,
            isEmpty,
            items ?? []);
    }

    private static CartItemDto CreateItemDto(
        Guid? variantId = null,
        Guid? productId = null,
        Guid? vendorId = null,
        int quantity = 1,
        bool isAvailable = true,
        List<string>? suspensionReasons = null)
    {
        return new CartItemDto(
            variantId ?? Guid.NewGuid(),
            productId ?? Guid.NewGuid(),
            vendorId ?? Guid.NewGuid(),
            quantity,
            isAvailable,
            suspensionReasons ?? []);
    }

    [Fact]
    public void ToResponse_ShouldMapCartFields()
    {
        // Arrange
        var cartId = Guid.NewGuid();
        var buyerId = Guid.NewGuid();

        var dto = CreateCartDto(
            cartId: cartId,
            buyerId: buyerId,
            market: "BY",
            isAnonymous: true,
            isEmpty: false);

        // Act
        var response = dto.ToResponse();

        // Assert
        using var _ = new AssertionScope();
        response.CartId.Should().Be(cartId.ToString());
        response.BuyerId.Should().Be(buyerId.ToString());
        response.Market.Should().Be("BY");
        response.IsAnonymous.Should().BeTrue();
        response.IsEmpty.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToResponse_ShouldPreserveIsAnonymousFlag(bool isAnonymous)
    {
        // Arrange
        var dto = CreateCartDto(isAnonymous: isAnonymous);

        // Act
        var response = dto.ToResponse();

        // Assert
        response.IsAnonymous.Should().Be(isAnonymous);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToResponse_ShouldPreserveIsEmptyFlag(bool isEmpty)
    {
        // Arrange
        var dto = CreateCartDto(isEmpty: isEmpty);

        // Act
        var response = dto.ToResponse();

        // Assert
        response.IsEmpty.Should().Be(isEmpty);
    }

    [Fact]
    public void ToResponse_ShouldMapItemFields()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var vendorId = Guid.NewGuid();

        var dto = CreateCartDto(items:
        [
            CreateItemDto(
                variantId: variantId,
                productId: productId,
                vendorId: vendorId,
                quantity: 3,
                isAvailable: true)
        ]);

        // Act
        var item = dto.ToResponse().Items.Should().ContainSingle().Subject;

        // Assert
        using var _ = new AssertionScope();
        item.VariantId.Should().Be(variantId.ToString());
        item.ProductId.Should().Be(productId.ToString());
        item.VendorId.Should().Be(vendorId.ToString());
        item.Quantity.Should().Be(3);
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToResponse_ShouldPreserveAvailability(bool isAvailable)
    {
        // Arrange
        var dto = CreateCartDto(items:
        [
            CreateItemDto(isAvailable: isAvailable)
        ]);

        // Act
        var item = dto.ToResponse().Items.Single();

        // Assert
        item.IsAvailable.Should().Be(isAvailable);
    }

    [Fact]
    public void ToResponse_ShouldMapAllItemsInDtoOrder()
    {
        // Arrange
        var variants = Enumerable.Range(0, 4)
            .Select(_ => Guid.NewGuid())
            .ToArray();

        var dto = CreateCartDto(items: [.. variants.Select(id => CreateItemDto(variantId: id))]);

        // Act
        var response = dto.ToResponse();

        // Assert
        response.Items.Select(i => i.VariantId)
            .Should()
            .Equal(variants.Select(id => id.ToString()));
    }

    [Fact]
    public void ToResponse_WhenItemHasSuspensionReasons_ShouldMapAllReasons()
    {
        // Arrange
        var reasons = new List<string>
        {
            "OutOfStock",
            "MarketUnavailable",
            "VendorSuspended"
        };

        var dto = CreateCartDto(items:
        [
            CreateItemDto(suspensionReasons: reasons)
        ]);

        // Act
        var item = dto.ToResponse().Items.Single();

        // Assert
        item.SuspensionReasons.Should().Equal(reasons);
    }

    [Fact]
    public void ToResponse_WithMixedItems_ShouldKeepAvailabilityAndReasonsPerItem()
    {
        // Arrange
        var availableVariant = Guid.NewGuid();
        var suspendedVariant = Guid.NewGuid();

        var dto = CreateCartDto(items:
        [
            CreateItemDto(
                variantId: availableVariant,
                quantity: 2,
                isAvailable: true),

            CreateItemDto(
                variantId: suspendedVariant,
                quantity: 5,
                isAvailable: false,
                suspensionReasons: ["OutOfStock", "VendorSuspended"])
        ]);

        // Act
        var response = dto.ToResponse();

        // Assert
        var available = response.Items.Single(i => i.VariantId == availableVariant.ToString());
        var suspended = response.Items.Single(i => i.VariantId == suspendedVariant.ToString());

        using var _ = new AssertionScope();

        available.IsAvailable.Should().BeTrue();
        available.SuspensionReasons.Should().BeEmpty();

        suspended.IsAvailable.Should().BeFalse();
        suspended.Quantity.Should().Be(5);
        suspended.SuspensionReasons.Should().Equal("OutOfStock", "VendorSuspended");
    }

    [Fact]
    public void ToResponse_ShouldReturnIndependentResponseCollections()
    {
        // Arrange
        var reasons = new List<string> { "OutOfStock" };

        var dto = CreateCartDto(items:
        [
            CreateItemDto(suspensionReasons: reasons)
        ]);

        // Act
        var response = dto.ToResponse();

        // Assert
        reasons.Add("VendorSuspended");

        response.Items.Single().SuspensionReasons
            .Should()
            .ContainSingle()
            .Which.Should()
            .Be("OutOfStock");
    }
}