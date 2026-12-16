using CartService.Domain.DomainEvents;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class MarkDeletedTests
{
    [Fact]
    public void MarkDeleted_ShouldRaiseSingleCartDeletedEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var cart = new CartBuilder().WithBuyerId(buyerId).WithoutDomainEvents().Build();

        // Act
        cart.MarkDeleted();

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartDeletedDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void MarkDeleted_ShouldNotChangeStateOrItems()
    {
        // Arrange
        var cart = new CartBuilder().WithItems(2).WithoutDomainEvents().Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        cart.MarkDeleted();

        // Assert
        using var _ = new AssertionScope();
        cart.Version.Should().Be(versionBefore);
        cart.UpdatedAt.Should().Be(updatedAtBefore);
        cart.Items.Should().HaveCount(2);
    }
}