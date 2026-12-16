using CartService.Domain.DomainEvents;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Entities.CartTests;

public class MarkAsRegisteredTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    [Fact]
    public void MarkAsRegistered_WhenCartIsAnonymous_ShouldReturnTrueAndClearFlag()
    {
        // Arrange
        var cart = new CartBuilder().Anonymous().WithoutDomainEvents().Build();

        // Act
        var result = cart.MarkAsRegistered(Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        cart.IsAnonymous.Should().BeFalse();
    }

    [Fact]
    public void MarkAsRegistered_WhenCartIsAnonymous_ShouldSetUpdatedAtAndIncrementVersion()
    {
        // Arrange
        var cart = new CartBuilder().Anonymous().WithoutDomainEvents().Build();
        var versionBefore = cart.Version;

        // Act
        cart.MarkAsRegistered(Now);

        // Assert
        using var _ = new AssertionScope();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void MarkAsRegistered_WhenCartIsAnonymous_ShouldRaiseSingleEventWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var cart = new CartBuilder().WithBuyerId(buyerId).Anonymous().WithoutDomainEvents().Build();

        // Act
        cart.MarkAsRegistered(Now);

        // Assert
        cart.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<CartRegisteredDomainEvent>()
            .Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public void MarkAsRegistered_WhenCartIsAlreadyRegistered_ShouldReturnFalseAndNotChangeCart()
    {
        // Arrange
        var cart = new CartBuilder().WithoutDomainEvents().Build();
        var versionBefore = cart.Version;
        var updatedAtBefore = cart.UpdatedAt;

        // Act
        var result = cart.MarkAsRegistered(Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        cart.Version.Should().Be(versionBefore);
        cart.UpdatedAt.Should().Be(updatedAtBefore);
        cart.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void MarkAsRegistered_CalledTwice_ShouldApplyOnlyFirstCall()
    {
        // Arrange
        var cart = new CartBuilder().Anonymous().WithoutDomainEvents().Build();
        var versionBefore = cart.Version;

        // Act
        var first = cart.MarkAsRegistered(Now);
        var second = cart.MarkAsRegistered(Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        first.Should().BeTrue();
        second.Should().BeFalse();
        cart.Version.Should().Be(versionBefore + 1);
        cart.UpdatedAt.Should().Be(Now);
        cart.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void MarkAsRegistered_ShouldNotChangeItemsMarketOrIdentity()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var cart = new CartBuilder().WithBuyerId(buyerId).WithMarket(Market.BY)
            .Anonymous().WithItems(2).WithoutDomainEvents().Build();
        var idBefore = cart.Id;
        var createdAtBefore = cart.CreatedAt;

        // Act
        cart.MarkAsRegistered(Now);

        // Assert
        using var _ = new AssertionScope();
        cart.Items.Should().HaveCount(2);
        cart.Market.Should().Be(Market.BY);
        cart.Id.Should().Be(idBefore);
        cart.BuyerId.Should().Be(buyerId);
        cart.CreatedAt.Should().Be(createdAtBefore);
    }
}