using CartService.Domain.DomainEvents;
using CartService.Domain.Models;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class CreateTests
{
    private static readonly Guid BuyerId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_WithValidData_ShouldInitializeCartFromArguments()
    {
        // Arrange
        var market = Market.US;

        // Act
        var cart = Cart.Create(BuyerId, market, isAnonymous: false, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Id.Should().NotBeEmpty();
        cart.BuyerId.Should().Be(BuyerId);
        cart.Market.Should().Be(market);
        cart.IsAnonymous.Should().BeFalse();
        cart.CreatedAt.Should().Be(Now);
    }

    [Fact]
    public void Create_WithValidData_ShouldStartWithEmptyItemsAndInitialState()
    {
        // Act
        var cart = Cart.Create(BuyerId, Market.US, isAnonymous: false, Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().BeEmpty();
        cart.IsEmpty.Should().BeTrue();
        cart.UpdatedAt.Should().BeNull();
        cart.Version.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Create_ShouldPreserveIsAnonymousFlag(bool isAnonymous)
    {
        // Act
        var cart = Cart.Create(BuyerId, Market.US, isAnonymous, Now);

        // Assert
        cart.IsAnonymous.Should().Be(isAnonymous);
    }

    [Fact]
    public void Create_ShouldRaiseSingleCartCreatedEventWithBuyerId()
    {
        // Act
        var cart = Cart.Create(BuyerId, Market.US, isAnonymous: false, Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartCreatedDomainEvent>()
            .Which.BuyerId.Should().Be(BuyerId);
    }

    [Fact]
    public void Create_CalledTwiceWithSameData_ShouldGenerateDifferentIds()
    {
        // Act
        var first = Cart.Create(BuyerId, Market.US, isAnonymous: false, Now);
        var second = Cart.Create(BuyerId, Market.US, isAnonymous: false, Now);

        // Assert
        first.Id.Should().NotBe(second.Id);
    }
}