using CartService.Application.Dtos;
using CartService.Application.Mapping;
using CartService.Domain.Enums;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;
using System.Text.Json;

namespace CartService.UnitTests.Application.Mapping;

public class CartMapperTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    private static CartBuilder CartBuilder() => new CartBuilder().WithoutDomainEvents();

    [Fact]
    public void ToDto_ShouldMapCartFields()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var cart = CartBuilder().WithBuyerId(buyerId).WithMarket(Market.BY).Anonymous().WithItems(1).Build();

        // Act
        var dto = cart.ToDto();

        // Assert
        using var _ = new AssertionScope();
        dto.CartId.Should().Be(cart.Id);
        dto.BuyerId.Should().Be(buyerId);
        dto.Market.ToString().Should().Be("BY");
        dto.IsAnonymous.Should().BeTrue();
        dto.IsEmpty.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToDto_ShouldPreserveIsAnonymousFlag(bool isAnonymous)
    {
        // Arrange
        var builder = CartBuilder();
        if (isAnonymous)
            builder.Anonymous();

        // Act
        var dto = builder.Build().ToDto();

        // Assert
        dto.IsAnonymous.Should().Be(isAnonymous);
    }

    [Fact]
    public void ToDto_WhenCartIsEmpty_ShouldReturnEmptyItemsAndIsEmptyTrue()
    {
        // Arrange
        var cart = CartBuilder().Build();

        // Act
        var dto = cart.ToDto();

        // Assert
        using var _ = new AssertionScope();
        dto.Items.Should().BeEmpty();
        dto.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void ToDto_ShouldMapEveryMarket()
    {
        // Arrange & Act & Assert
        foreach (var market in Market.All)
            CartBuilder().WithMarket(market).Build().ToDto().Market.ToString().Should().Be(market.Code);
    }

    [Fact]
    public void ToDto_ShouldMapItemFields()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var vendorId = Guid.NewGuid();
        var cart = CartBuilder().WithItem(productId, 3, variantId, vendorId).Build();

        // Act
        var item = cart.ToDto().Items.Should().ContainSingle().Subject;

        // Assert
        using var _ = new AssertionScope();
        item.VariantId.Should().Be(variantId);
        item.ProductId.Should().Be(productId);
        item.VendorId.Should().Be(vendorId);
        item.Quantity.Should().Be(3);
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
    }

    [Fact]
    public void ToDto_ShouldMapAllItemsInCartOrder()
    {
        // Arrange
        var variants = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        var builder = CartBuilder();
        foreach (var variantId in variants)
            builder.WithItem(Guid.NewGuid(), 1, variantId);

        // Act
        var dto = builder.Build().ToDto();

        // Assert
        dto.Items.Select(i => i.VariantId).Should().Equal(variants);
    }

    [Fact]
    public void ToDto_WhenItemIsSuspended_ShouldReportUnavailableWithReasonName()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartBuilder()
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, 1, variantId)
            .Build();

        // Act
        var item = cart.ToDto().Items.Single();

        // Assert
        using var _ = new AssertionScope();
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().Equal(nameof(SuspensionReason.MarketUnavailable));
    }

    [Fact]
    public void ToDto_WhenItemHasSeveralReasons_ShouldMapAllOfThem()
    {
        // Arrange
        var cart = CartBuilder()
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .Build();
        cart.Items.Single().Suspend(SuspensionReason.OutOfStock, Now);

        // Act
        var item = cart.ToDto().Items.Single();

        // Assert
        item.SuspensionReasons.Should().BeEquivalentTo(
            nameof(SuspensionReason.MarketUnavailable),
            nameof(SuspensionReason.OutOfStock));
    }

    [Fact]
    public void ToDto_WithMixedItems_ShouldKeepAvailabilityPerItem()
    {
        // Arrange
        var availableVariant = Guid.NewGuid();
        var suspendedVariant = Guid.NewGuid();
        var cart = CartBuilder()
            .WithItem(Guid.NewGuid(), 2, availableVariant)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock, 5, suspendedVariant)
            .Build();

        // Act
        var dto = cart.ToDto();

        // Assert
        using var _ = new AssertionScope();
        dto.Items.Single(i => i.VariantId == availableVariant).IsAvailable.Should().BeTrue();
        dto.Items.Single(i => i.VariantId == availableVariant).SuspensionReasons.Should().BeEmpty();
        dto.Items.Single(i => i.VariantId == suspendedVariant).IsAvailable.Should().BeFalse();
        dto.Items.Single(i => i.VariantId == suspendedVariant).Quantity.Should().Be(5);
    }

    [Fact]
    public void ToDto_ShouldReturnSnapshot_NotAffectedByLaterCartChanges()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var cart = CartBuilder().WithItem(Guid.NewGuid(), 2, variantId).Build();
        var dto = cart.ToDto();

        // Act
        cart.RemoveItem(variantId, Now);

        // Assert
        using var _ = new AssertionScope();
        dto.Items.Should().ContainSingle();
        dto.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void ToDto_Result_ShouldSurviveJsonRoundTrip()
    {
        // Arrange
        var cart = CartBuilder()
            .WithMarket(Market.BY)
            .WithItem(Guid.NewGuid(), 3)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, 2)
            .Build();
        var dto = cart.ToDto();

        // Act
        var json = JsonSerializer.Serialize(dto);
        var restored = JsonSerializer.Deserialize<CartDto>(json);

        // Assert
        restored.Should().BeEquivalentTo(dto);
    }
}