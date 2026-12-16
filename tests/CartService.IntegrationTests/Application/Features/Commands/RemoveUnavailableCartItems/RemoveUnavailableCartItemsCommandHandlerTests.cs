using CartService.Application.Features.Commands.RemoveUnavailableCartItems;
using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Common;
using CartService.Tests.Infrastructure;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;

namespace CartService.IntegrationTests.Application.Features.Commands.RemoveUnavailableCartItems;

[Collection(DatabaseCollection.Name)]
public class RemoveUnavailableCartItemsCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private async Task<Result> HandleAsync(RemoveUnavailableCartItemsCommand command)
    {
        await using var context = Db.CreateContext();
        var handler = new RemoveUnavailableCartItemsCommandHandler(context, Time);

        return await handler.Handle(command, CancellationToken.None);
    }

    [Fact]
    public async Task Handle_WhenSomeItemsAreSuspended_ShouldRemoveOnlyUnavailableAndPersist()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var availableA = Guid.NewGuid();
        var availableB = Guid.NewGuid();
        var existing = new CartBuilder()
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 2, availableA)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .WithItem(Guid.NewGuid(), 4, availableB)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock)
            .Build();
        await SeedCartAsync(existing);

        // Act
        var result = await HandleAsync(new(buyerId));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Items.Select(i => i.VariantId).Should().BeEquivalentTo([availableA, availableB]);
        cart.Items.Should().OnlyContain(i => i.IsAvailable);
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(existing.Version + 1);
    }

    [Fact]
    public async Task Handle_WhenSomeItemsAreSuspended_ShouldDeleteOnlyUnavailableRowsFromDatabase()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder()
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid())
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock)
            .Build());
        (await CountCartItemsAsync()).Should().Be(3);

        // Act
        await HandleAsync(new(buyerId));

        // Assert
        (await CountCartItemsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Handle_WhenAllItemsAreSuspended_ShouldKeepEmptyCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder()
            .WithBuyerId(buyerId)
            .WithMarket(Market.BY)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock)
            .Build();
        await SeedCartAsync(existing);

        // Act
        var result = await HandleAsync(new(buyerId));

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
    public async Task Handle_WhenItemHasSeveralReasons_ShouldRemoveIt()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = new CartBuilder()
            .WithBuyerId(buyerId)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 1, variantId)
            .WithItem(Guid.NewGuid())
            .Build();
        cart.Items.Single(i => i.VariantId == variantId).Suspend(SuspensionReason.OutOfStock, Now.AddMinutes(-1));
        await SeedCartAsync(cart);

        // Act
        await HandleAsync(new(buyerId));

        // Assert
        (await ReadCartAsync(buyerId))!.Items.Should().NotContain(i => i.VariantId == variantId)
            .And.HaveCount(1);
    }

    [Fact]
    public async Task Handle_WhenItemWasRestored_ShouldKeepIt()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var cart = new CartBuilder()
            .WithBuyerId(buyerId)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 1, variantId)
            .Build();
        cart.Items.Single().TryRestore(SuspensionReason.MarketUnavailable, Now.AddMinutes(-1));
        await SeedCartAsync(cart);

        // Act
        await HandleAsync(new(buyerId));

        // Assert
        (await ReadCartAsync(buyerId))!.Items.Should().ContainSingle().Which.VariantId.Should().Be(variantId);
    }

    [Fact]
    public async Task Handle_ShouldNotChangeQuantitiesOfRemainingItems()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder()
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 3)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, quantity: 5)
            .Build());

        // Act
        await HandleAsync(new(buyerId));

        // Assert
        (await ReadCartAsync(buyerId))!.Items.Should().ContainSingle()
            .Which.Quantity.Should().Be(Qty.Of(3));
    }

    [Fact]
    public async Task Handle_ShouldRemoveUnavailableItemsOnlyFromCartOfRequestedBuyer()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherBuyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable).Build());
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherBuyerId)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable).Build());

        // Act
        await HandleAsync(new(buyerId));

        // Assert
        using var _ = new AssertionScope();
        (await ReadCartAsync(buyerId))!.Items.Should().BeEmpty();
        (await ReadCartAsync(otherBuyerId))!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenAllItemsAreAvailable_ShouldReturnSuccessAndNotChangeStoredCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).WithItems(3).Build();
        await SeedCartAsync(existing);

        // Act
        var result = await HandleAsync(new(buyerId));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Items.Should().HaveCount(3);
        cart.Version.Should().Be(existing.Version);
        cart.UpdatedAt.Should().Be(existing.UpdatedAt);
    }

    [Fact]
    public async Task Handle_WhenCartIsEmpty_ShouldReturnSuccessAndNotChangeStoredCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).Build();
        await SeedCartAsync(existing);

        // Act
        var result = await HandleAsync(new(buyerId));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Version.Should().Be(existing.Version);
        cart.UpdatedAt.Should().Be(existing.UpdatedAt);
    }

    [Fact]
    public async Task Handle_WhenCalledTwice_ShouldApplyOnlyFirstCall()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder()
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid())
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .Build();
        await SeedCartAsync(existing);
        await HandleAsync(new(buyerId));
        Time.Advance(TimeSpan.FromMinutes(1));

        // Act
        var second = await HandleAsync(new(buyerId));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        second.IsSuccess.Should().BeTrue();
        cart!.Items.Should().ContainSingle();
        cart.Version.Should().Be(existing.Version + 1);
        cart.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Handle_WhenBuyerHasNoCart_ShouldReturnNotFoundAndNotCreateCart()
    {
        // Act
        var result = await HandleAsync(new(Guid.NewGuid()));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartErrors.NotFound());
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenOnlyOtherBuyerHasCart_ShouldReturnNotFoundAndNotTouchOtherCart()
    {
        // Arrange
        var otherBuyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherBuyerId)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable).Build());

        // Act
        var result = await HandleAsync(new(Guid.NewGuid()));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartErrors.NotFound());
        (await ReadCartAsync(otherBuyerId))!.Items.Should().ContainSingle();
    }
}