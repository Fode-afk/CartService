using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Entities.CartItemTests;

public class SetQuantityTests
{
    private static readonly DateTimeOffset AddedAt = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = AddedAt.AddMinutes(5);

    private static CartItem ItemWithQuantity(int quantity) =>
        new CartItemBuilder()
            .WithQuantity(quantity)
            .WithAvailableQuantity(100)
            .AddedAt(AddedAt)
            .Build();

    private static CartItem SuspendedItemWithQuantity(int quantity) =>
        new CartItemBuilder()
            .WithQuantity(quantity)
            .WithAvailableQuantity(100)
            .AddedAt(AddedAt)
            .Suspended(SuspensionReason.MarketUnavailable)
            .Build();

    [Theory]
    [InlineData(2, 5)]   
    [InlineData(5, 2)]
    [InlineData(1, 100)]
    public void SetQuantity_WithDifferentValidQuantity_ShouldReturnSuccessAndReplaceQuantity(
        int current, int target)
    {
        // Arrange
        var item = ItemWithQuantity(current);

        // Act
        var result = item.SetQuantity(Qty.Of(target), Qty.Of(100), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        item.Quantity.Should().Be(Qty.Of(target));
    }

    [Fact]
    public void SetQuantity_WithDifferentValidQuantity_ShouldSetUpdatedAt()
    {
        // Arrange
        var item = ItemWithQuantity(2);

        // Act
        item.SetQuantity(Qty.Of(3), Qty.Of(10), Now);

        // Assert
        item.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void SetQuantity_WhenQuantityEqualsAvailable_ShouldReturnSuccess()
    {
        // Arrange
        var item = ItemWithQuantity(2);

        // Act
        var result = item.SetQuantity(Qty.Of(5), Qty.Of(5), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        item.Quantity.Should().Be(Qty.Of(5));
    }

    [Fact]
    public void SetQuantity_WhenDecreasingAndCurrentQuantityAboveAvailable_ShouldReturnSuccess()
    {
        // Arrange
        var item = ItemWithQuantity(5);

        // Act
        var result = item.SetQuantity(Qty.Of(3), Qty.Of(3), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        item.Quantity.Should().Be(Qty.Of(3));
    }

    [Fact]
    public void SetQuantity_WhenQuantityIsTheSame_ShouldReturnSuccessWithoutChangingState()
    {
        // Arrange
        var item = ItemWithQuantity(3);
        var updatedAtBefore = item.UpdatedAt;

        // Act
        var result = item.SetQuantity(Qty.Of(3), Qty.Of(10), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        AssertStateUnchanged(item, expectedQuantity: 3, expectedUpdatedAt: updatedAtBefore);
    }

    [Fact]
    public void SetQuantity_WhenQuantityIsTheSameAndItemIsSuspended_ShouldReturnSuccess()
    {
        // Arrange
        var item = SuspendedItemWithQuantity(3);
        var updatedAtBefore = item.UpdatedAt;

        // Act
        var result = item.SetQuantity(Qty.Of(3), Qty.Of(10), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        AssertStateUnchanged(item, expectedQuantity: 3, expectedUpdatedAt: updatedAtBefore);
    }

    [Fact]
    public void SetQuantity_WhenQuantityIsTheSameAndExceedsAvailable_ShouldReturnSuccess()
    {
        // Arrange
        var item = ItemWithQuantity(5);
        var updatedAtBefore = item.UpdatedAt;

        // Act
        var result = item.SetQuantity(Qty.Of(5), Qty.Of(2), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        AssertStateUnchanged(item, expectedQuantity: 5, expectedUpdatedAt: updatedAtBefore);
    }

    [Fact]
    public void SetQuantity_WhenItemIsSuspended_ShouldReturnUnavailableError()
    {
        // Arrange
        var item = SuspendedItemWithQuantity(2);
        var updatedAtBefore = item.UpdatedAt;

        // Act
        var result = item.SetQuantity(Qty.Of(3), Qty.Of(10), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.Unavailable());
        AssertStateUnchanged(item, expectedQuantity: 2, expectedUpdatedAt: updatedAtBefore);
    }

    [Fact]
    public void SetQuantity_WhenQuantityIsZero_ShouldReturnInvalidQuantityError()
    {
        // Arrange
        var item = ItemWithQuantity(2);
        var updatedAtBefore = item.UpdatedAt;

        // Act
        var result = item.SetQuantity(Qty.Zero, Qty.Of(10), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.InvalidQuantity());
        AssertStateUnchanged(item, expectedQuantity: 2, expectedUpdatedAt: updatedAtBefore);
    }

    [Theory]
    [InlineData(2, 6, 5)] 
    [InlineData(5, 6, 5)] 
    [InlineData(2, 1, 0)]
    public void SetQuantity_WhenQuantityExceedsAvailable_ShouldReturnMaxQuantityReachedError(
        int current, int target, int available)
    {
        // Arrange
        var item = ItemWithQuantity(current);
        var availableQuantity = Qty.Of(available);
        var updatedAtBefore = item.UpdatedAt;

        // Act
        var result = item.SetQuantity(Qty.Of(target), availableQuantity, Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.MaxQuantityReached(availableQuantity));
        AssertStateUnchanged(item, expectedQuantity: current, expectedUpdatedAt: updatedAtBefore);
    }

    [Fact]
    public void SetQuantity_WhenItemIsSuspendedAndQuantityIsZero_ShouldReturnUnavailableFirst()
    {
        // Arrange
        var item = SuspendedItemWithQuantity(2);

        // Act
        var result = item.SetQuantity(Qty.Zero, Qty.Of(10), Now);

        // Assert
        result.Error.Should().Be(CartItemErrors.Unavailable());
    }

    [Fact]
    public void SetQuantity_WhenItemIsSuspendedAndQuantityExceedsAvailable_ShouldReturnUnavailableFirst()
    {
        // Arrange
        var item = SuspendedItemWithQuantity(2);

        // Act
        var result = item.SetQuantity(Qty.Of(10), Qty.Of(5), Now);

        // Assert
        result.Error.Should().Be(CartItemErrors.Unavailable());
    }

    private static void AssertStateUnchanged(
        CartItem item,
        int expectedQuantity, 
        DateTimeOffset? expectedUpdatedAt)
    {
        using var _ = new AssertionScope();
        item.Quantity.Should().Be(Qty.Of(expectedQuantity));
        item.UpdatedAt.Should().Be(expectedUpdatedAt);
    }
}