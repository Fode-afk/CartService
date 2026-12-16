using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Entities.CartItemTests;

public class IncreaseTests
{
    private static readonly DateTimeOffset AddedAt = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = AddedAt.AddMinutes(5);

    private static CartItem ItemWithQuantity(int quantity) =>
        new CartItemBuilder().WithQuantity(quantity).WithAvailableQuantity(100).AddedAt(AddedAt).Build();

    [Theory]
    [InlineData(1, 1, 2)]
    [InlineData(2, 3, 5)]
    [InlineData(10, 90, 100)]
    public void Increase_WithValidDelta_ShouldReturnSuccessAndAddDeltaToQuantity(
        int current, int delta, int expected)
    {
        // Arrange
        var item = ItemWithQuantity(current);

        // Act
        var result = item.Increase(Qty.Of(delta), Qty.Of(100), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        item.Quantity.Should().Be(Qty.Of(expected));
    }

    [Fact]
    public void Increase_WithValidDelta_ShouldSetUpdatedAt()
    {
        // Arrange
        var item = ItemWithQuantity(2);

        // Act
        item.Increase(Qty.Of(1), Qty.Of(10), Now);

        // Assert
        item.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void Increase_WhenNewQuantityEqualsAvailable_ShouldReturnSuccess()
    {
        // Arrange
        var item = ItemWithQuantity(3);

        // Act
        var result = item.Increase(Qty.Of(2), Qty.Of(5), Now);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        item.Quantity.Should().Be(Qty.Of(5));
    }

    [Fact]
    public void Increase_WhenItemIsSuspended_ShouldReturnUnavailableError()
    {
        // Arrange
        var item = new CartItemBuilder()
            .WithQuantity(2)
            .Suspended(SuspensionReason.MarketUnavailable)
            .Build();

        // Act
        var result = item.Increase(Qty.Of(1), Qty.Of(10), Now);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.Unavailable());
    }

    [Fact]
    public void Increase_WhenDeltaIsZero_ShouldReturnInvalidQuantityError()
    {
        // Arrange
        var item = ItemWithQuantity(2);

        // Act
        var result = item.Increase(Qty.Zero, Qty.Of(10), Now);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.InvalidQuantity());
    }

    [Theory]
    [InlineData(5, 1, 5)] 
    [InlineData(2, 9, 10)]
    [InlineData(1, 100, 50)]
    public void Increase_WhenNewQuantityExceedsAvailable_ShouldReturnMaxQuantityReachedError(
        int current, int delta, int available)
    {
        // Arrange
        var item = ItemWithQuantity(current);
        var availableQuantity = Qty.Of(available);

        // Act
        var result = item.Increase(Qty.Of(delta), availableQuantity, Now);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartItemErrors.MaxQuantityReached(availableQuantity));
    }

    [Fact]
    public void Increase_WhenItemIsSuspendedAndDeltaIsZero_ShouldReturnUnavailableFirst()
    {
        // Arrange
        var item = new CartItemBuilder().Suspended(SuspensionReason.MarketUnavailable).Build();

        // Act
        var result = item.Increase(Qty.Zero, Qty.Of(10), Now);

        // Assert
        result.Error.Should().Be(CartItemErrors.Unavailable());
    }

    [Fact]
    public void Increase_WhenDeltaIsZeroAndQuantityAlreadyAboveAvailable_ShouldReturnInvalidQuantityFirst()
    {
        // Arrange
        var item = ItemWithQuantity(5);

        // Act
        var result = item.Increase(Qty.Zero, Qty.Of(3), Now);

        // Assert
        result.Error.Should().Be(CartItemErrors.InvalidQuantity());
    }

    [Fact]
    public void Increase_WhenItemIsSuspended_ShouldNotChangeState()
    {
        // Arrange
        var item = new CartItemBuilder().WithQuantity(2).Suspended(SuspensionReason.MarketUnavailable).Build();
        var updatedAtBefore = item.UpdatedAt;

        // Act
        item.Increase(Qty.Of(1), Qty.Of(10), Now);

        // Assert
        AssertStateUnchanged(item, expectedQuantity: 2, expectedUpdatedAt: updatedAtBefore);
    }

    [Fact]
    public void Increase_WhenDeltaIsZero_ShouldNotChangeState()
    {
        // Arrange
        var item = ItemWithQuantity(2);
        var updatedAtBefore = item.UpdatedAt;

        // Act
        item.Increase(Qty.Zero, Qty.Of(10), Now);

        // Assert
        AssertStateUnchanged(item, expectedQuantity: 2, expectedUpdatedAt: updatedAtBefore);
    }

    [Fact]
    public void Increase_WhenNewQuantityExceedsAvailable_ShouldNotChangeState()
    {
        // Arrange
        var item = ItemWithQuantity(5);
        var updatedAtBefore = item.UpdatedAt;

        // Act
        item.Increase(Qty.Of(1), Qty.Of(5), Now);

        // Assert
        AssertStateUnchanged(item, expectedQuantity: 5, expectedUpdatedAt: updatedAtBefore);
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