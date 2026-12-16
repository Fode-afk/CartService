using CartService.Domain.Errors;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Entities.CartItemTests;

public class CreateTests
{
    private static readonly Guid VariantId = Guid.NewGuid();
    private static readonly Guid ProductId = Guid.NewGuid();
    private static readonly Guid VendorId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_WithValidData_ShouldReturnSuccessWithInitializedItem()
    {
        // Arrange
        var quantity = Qty.Of(2);
        var availableQuantity = Qty.Of(10);

        // Act
        var result = CartItem.Create(VariantId, ProductId, VendorId, quantity, availableQuantity, Now);

        // Assert
        result.IsSuccess.Should().BeTrue();

        var item = result.Value;
        using var _ = new AssertionScope();
        item.Id.Should().NotBeEmpty();
        item.VariantId.Should().Be(VariantId);
        item.ProductId.Should().Be(ProductId);
        item.VendorId.Should().Be(VendorId);
        item.Quantity.Should().Be(quantity);
        item.AddedAt.Should().Be(Now);
        item.UpdatedAt.Should().BeNull();
        item.SuspensionReasons.Should().BeEmpty();
        item.IsAvailable.Should().BeTrue();
    }

    [Fact]
    public void Create_WhenQuantityEqualsAvailableQuantity_ShouldReturnSuccess()
    {
        // Arrange
        var quantity = Qty.Of(5);
        var availableQuantity = Qty.Of(5);

        // Act
        var result = CartItem.Create(VariantId, ProductId, VendorId, quantity, availableQuantity, Now);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Quantity.Should().Be(quantity);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void Create_WhenQuantityIsZero_ShouldReturnInvalidQuantityError(int available)
    {
        // Arrange
        var quantity = Qty.Of(0);
        var availableQuantity = Qty.Of(available);

        // Act
        var result = CartItem.Create(VariantId, ProductId, VendorId, quantity, availableQuantity, Now);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.InvalidQuantity());
    }

    [Theory]
    [InlineData(6, 5)]
    [InlineData(1, 0)]
    [InlineData(100, 99)]
    public void Create_WhenQuantityExceedsAvailable_ShouldReturnMaxQuantityReachedError(
        int requested, int available)
    {
        // Arrange
        var quantity = Qty.Of(requested);
        var availableQuantity = Qty.Of(available);

        // Act
        var result = CartItem.Create(VariantId, ProductId, VendorId, quantity, availableQuantity, Now);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.MaxQuantityReached(availableQuantity));
    }

    [Fact]
    public void Create_CalledTwiceWithSameData_ShouldGenerateDifferentIds()
    {
        // Arrange
        var quantity = Qty.Of(1);
        var availableQuantity = Qty.Of(10);

        // Act
        var first = CartItem.Create(VariantId, ProductId, VendorId, quantity, availableQuantity, Now);
        var second = CartItem.Create(VariantId, ProductId, VendorId, quantity, availableQuantity, Now);

        // Assert
        first.Value.Id.Should().NotBe(second.Value.Id);
    }
}