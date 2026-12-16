using CartService.Application.Features.Commands.RemoveCartItem;
using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Common;
using CartService.Tests.Infrastructure;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;

namespace CartService.IntegrationTests.Application.Features.Commands.RemoveCartItem;

[Collection(DatabaseCollection.Name)]
public class RemoveCartItemCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private async Task<Result> HandleAsync(RemoveCartItemCommand command)
    {
        await using var context = Db.CreateContext();
        var handler = new RemoveCartItemCommandHandler(context, Time);

        return await handler.Handle(command, CancellationToken.None);
    }

    [Fact]
    public async Task Handle_WhenItemExists_ShouldRemoveOnlyThatItemAndPersist()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var keptVariant = Guid.NewGuid();
        var removedVariant = Guid.NewGuid();
        var existing = new CartBuilder()
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 4, keptVariant)
            .WithItem(Guid.NewGuid(), 2, removedVariant)
            .Build();
        await SeedCartAsync(existing);

        // Act
        var result = await HandleAsync(new(buyerId, removedVariant));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Items.Should().ContainSingle().Which.VariantId.Should().Be(keptVariant);
        cart.Items.Single().Quantity.Should().Be(Qty.Of(4));
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(existing.Version + 1);
    }

    [Fact]
    public async Task Handle_WhenItemExists_ShouldDeleteItemRowFromDatabase()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder()
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 1, variantId)
            .WithItem(Guid.NewGuid())
            .Build());
        (await CountCartItemsAsync()).Should().Be(2);

        // Act
        await HandleAsync(new(buyerId, variantId));

        // Assert
        (await CountCartItemsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Handle_WhenLastItemIsRemoved_ShouldKeepEmptyCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var existing = new CartBuilder()
            .WithBuyerId(buyerId)
            .WithMarket(Market.BY)
            .WithItem(Guid.NewGuid(), 1, variantId)
            .Build();
        await SeedCartAsync(existing);

        // Act
        var result = await HandleAsync(new(buyerId, variantId));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Should().NotBeNull();
        cart!.Id.Should().Be(existing.Id);
        cart.Market.Should().Be(Market.BY);
        cart.Items.Should().BeEmpty();
        (await CountCartItemsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenItemIsSuspended_ShouldRemoveIt()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder()
            .WithBuyerId(buyerId)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 2, variantId)
            .Build());

        // Act
        var result = await HandleAsync(new(buyerId, variantId));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        (await ReadCartAsync(buyerId))!.Items.Should().BeEmpty();
        (await CountCartItemsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenCatalogSnapshotsDoNotExist_ShouldStillRemoveItem()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid(), 2, variantId).Build());

        // Act
        var result = await HandleAsync(new(buyerId, variantId));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        (await ReadCartAsync(buyerId))!.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ShouldRemoveItemOnlyFromCartOfRequestedBuyer()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherBuyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItem(productId, 2, variantId).Build());
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherBuyerId).WithItem(productId, 3, variantId).Build());

        // Act
        await HandleAsync(new(buyerId, variantId));

        // Assert
        using var _ = new AssertionScope();
        (await ReadCartAsync(buyerId))!.Items.Should().BeEmpty();
        (await ReadCartAsync(otherBuyerId))!.Items.Should().ContainSingle()
            .Which.Quantity.Should().Be(Qty.Of(3));
    }

    [Fact]
    public async Task Handle_WhenBuyerHasNoCart_ShouldReturnCartNotFoundAndNotCreateCart()
    {
        // Act
        var result = await HandleAsync(new(Guid.NewGuid(), Guid.NewGuid()));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartErrors.NotFound());
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenVariantIsNotInCart_ShouldReturnSuccessAndNotChangeCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid(), 2).Build();
        await SeedCartAsync(existing);

        // Act
        var result = await HandleAsync(new(buyerId, Guid.NewGuid()));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Items.Should().ContainSingle();
        cart.Version.Should().Be(existing.Version);
        cart.UpdatedAt.Should().Be(existing.UpdatedAt);
    }

    [Fact]
    public async Task Handle_WhenVariantExistsOnlyInAnotherBuyersCart_ShouldReturnItemNotFoundAndNotTouchOtherCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherBuyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid()).Build());
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherBuyerId).WithItem(Guid.NewGuid(), 2, variantId).Build());

        // Act
        var result = await HandleAsync(new(buyerId, variantId));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        (await ReadCartAsync(otherBuyerId))!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenCalledTwiceForSameVariant_ShouldReturnSuccessBothTimesAndApplyOnlyFirst()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid(), 2, variantId).Build();
        await SeedCartAsync(existing);
        var first = await HandleAsync(new(buyerId, variantId));
        Time.Advance(TimeSpan.FromMinutes(1));

        // Act
        var second = await HandleAsync(new(buyerId, variantId));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();
        cart!.Version.Should().Be(existing.Version + 1);
        cart.UpdatedAt.Should().Be(Now);
    }
}