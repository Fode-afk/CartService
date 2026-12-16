using CartService.Application.Features.Commands.ChangeCartItemQuantity;
using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.Domain.Models;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Common;
using CartService.Tests.Infrastructure;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;

namespace CartService.IntegrationTests.Application.Features.Commands.ChangeCartItemQuantity;

[Collection(DatabaseCollection.Name)]
public class ChangeCartItemQuantityCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private async Task<Result> HandleAsync(ChangeCartItemQuantityCommand command)
    {
        await using var context = Db.CreateContext();
        var handler = new ChangeCartItemQuantityCommandHandler(context, Time);

        return await handler.Handle(command, CancellationToken.None);
    }
    private async Task<(Cart Cart, Guid VariantId)> SeedCartWithItemAsync(
        Guid buyerId, int quantity, int available, SuspensionReason? suspendedWith = null)
    {
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();

        var builder = new CartBuilder().WithBuyerId(buyerId).WithMarket(Market.DE);
        _ = suspendedWith is { } reason
            ? builder.WithSuspendedItem(productId, reason, quantity, variantId)
            : builder.WithItem(productId, quantity, variantId);

        var cart = builder.Build();
        await SeedCartAsync(cart);
        await SeedInventoryAsync(variantId, available);

        return (cart, variantId);
    }

    [Theory]
    [InlineData(2, 5, 10)] 
    [InlineData(5, 2, 10)] 
    [InlineData(2, 5, 5)] 
    public async Task Handle_WithDifferentValidQuantity_ShouldReplaceQuantityAndPersist(
        int current, int target, int available)
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var (existing, variantId) = await SeedCartWithItemAsync(buyerId, current, available);

        // Act
        var result = await HandleAsync(new(buyerId, variantId, target));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        var item = cart!.Items.Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        item.Quantity.Should().Be(Qty.Of(target));
        item.UpdatedAt.Should().Be(Now);
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(existing.Version + 1);
    }

    [Fact]
    public async Task Handle_WhenDecreasingAndStockIsBelowCartQuantity_ShouldAllowDecrease()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var (_, variantId) = await SeedCartWithItemAsync(buyerId, quantity: 5, available: 3);

        // Act
        var result = await HandleAsync(new(buyerId, variantId, 3));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        (await ReadCartAsync(buyerId))!.Items.Single().Quantity.Should().Be(Qty.Of(3));
    }

    [Fact]
    public async Task Handle_WhenQuantityIsTheSame_ShouldReturnSuccessAndNotChangeStoredCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var (existing, variantId) = await SeedCartWithItemAsync(buyerId, quantity: 3, available: 10);

        // Act
        var result = await HandleAsync(new(buyerId, variantId, 3));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Version.Should().Be(existing.Version);
        cart.UpdatedAt.Should().Be(existing.UpdatedAt);
    }

    [Fact]
    public async Task Handle_ShouldChangeOnlyCartOfRequestedBuyer()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherBuyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();

        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItem(productId, 2, variantId).Build());
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherBuyerId).WithItem(productId, 2, variantId).Build());
        await SeedInventoryAsync(variantId, 10);

        // Act
        await HandleAsync(new(buyerId, variantId, 7));

        // Assert
        using var _ = new AssertionScope();
        (await ReadCartAsync(buyerId))!.Items.Single().Quantity.Should().Be(Qty.Of(7));
        (await ReadCartAsync(otherBuyerId))!.Items.Single().Quantity.Should().Be(Qty.Of(2));
    }

    [Fact]
    public async Task Handle_WhenQuantityIsZero_ShouldRemoveOnlyThatItemAndPersist()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var keptVariant = Guid.NewGuid();
        var removedVariant = Guid.NewGuid();
        var cart = new CartBuilder()
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 4, keptVariant)
            .WithItem(Guid.NewGuid(), 2, removedVariant)
            .Build();
        await SeedCartAsync(cart);
        await SeedInventoryAsync(removedVariant, 10);

        // Act
        var result = await HandleAsync(new(buyerId, removedVariant, 0));

        // Assert
        var stored = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        stored!.Items.Should().ContainSingle().Which.VariantId.Should().Be(keptVariant);
        stored.Version.Should().Be(cart.Version + 1);
        stored.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Handle_WhenSuspendedItemIsRemoved_ShouldRemoveIt()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var (_, variantId) = await SeedCartWithItemAsync(
            buyerId, quantity: 2, available: 10, suspendedWith: SuspensionReason.MarketUnavailable);

        // Act
        var result = await HandleAsync(new(buyerId, variantId, 0));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        (await ReadCartAsync(buyerId))!.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenQuantityIsZeroAndInventorySnapshotIsMissing_ShouldStillRemoveItem()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid(), 2, variantId).Build());

        // Act
        var result = await HandleAsync(new(buyerId, variantId, 0));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        (await ReadCartAsync(buyerId))!.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenQuantityIsZeroAndVariantIsNotInCart_ShouldReturnItemNotFoundAndNotChangeCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var (existing, _) = await SeedCartWithItemAsync(buyerId, quantity: 2, available: 10);

        // Act
        var result = await HandleAsync(new(buyerId, Guid.NewGuid(), 0));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.NotFound());
        cart!.Version.Should().Be(existing.Version);
        cart.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenBuyerHasNoCart_ShouldReturnCartNotFoundAndNotCreateCart()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 10);

        // Act
        var result = await HandleAsync(new(Guid.NewGuid(), variantId, 3));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartErrors.NotFound());
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenBuyerHasNoCartAndQuantityIsNegative_ShouldReturnCartNotFoundFirst()
    {
        // Arrange
        var result = await HandleAsync(new(Guid.NewGuid(), Guid.NewGuid(), -1));

        // Assert
        result.Error.Should().Be(CartErrors.NotFound());
    }

    [Fact]
    public async Task Handle_WhenVariantIsNotInCart_ShouldReturnItemNotFoundAndNotChangeCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var (existing, _) = await SeedCartWithItemAsync(buyerId, quantity: 2, available: 10);
        var anotherVariant = Guid.NewGuid();
        await SeedInventoryAsync(anotherVariant, 10);

        // Act
        var result = await HandleAsync(new(buyerId, anotherVariant, 3));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.NotFound());
        cart!.Version.Should().Be(existing.Version);
        cart.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenQuantityIsNegative_ShouldReturnFailureAndNotChangeCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var (existing, variantId) = await SeedCartWithItemAsync(buyerId, quantity: 2, available: 10);

        // Act
        var result = await HandleAsync(new(buyerId, variantId, -1));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        cart!.Version.Should().Be(existing.Version);
        cart.Items.Single().Quantity.Should().Be(Qty.Of(2));
    }

    [Fact]
    public async Task Handle_WhenInventorySnapshotIsMissing_ShouldReturnInventoryNotFoundAndNotChangeCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid(), 2, variantId).Build();
        await SeedCartAsync(existing);

        // Act
        var result = await HandleAsync(new(buyerId, variantId, 3));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.Error.Should().Be(ProductVariantInventorySnapshotErrors.NotFound());
        cart!.Version.Should().Be(existing.Version);
        cart.Items.Single().Quantity.Should().Be(Qty.Of(2));
    }

    [Theory]
    [InlineData(2, 6, 5)]
    [InlineData(5, 6, 5)]
    public async Task Handle_WhenQuantityExceedsAvailable_ShouldReturnErrorAndNotChangeCart(
        int current, int target, int available)
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var (existing, variantId) = await SeedCartWithItemAsync(buyerId, current, available);

        // Act
        var result = await HandleAsync(new(buyerId, variantId, target));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.MaxQuantityReached(Qty.Of(available)));
        cart!.Version.Should().Be(existing.Version);
        cart.Items.Single().Quantity.Should().Be(Qty.Of(current));
    }

    [Fact]
    public async Task Handle_WhenItemIsSuspended_ShouldReturnUnavailableAndNotChangeCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var (existing, variantId) = await SeedCartWithItemAsync(
            buyerId, quantity: 2, available: 10, suspendedWith: SuspensionReason.MarketUnavailable);

        // Act
        var result = await HandleAsync(new(buyerId, variantId, 3));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.Unavailable());
        cart!.Version.Should().Be(existing.Version);
        cart.Items.Single().Quantity.Should().Be(Qty.Of(2));
        cart.Items.Single().SuspensionReasons.Should().ContainSingle();
    }
}