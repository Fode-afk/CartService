using CartService.Application.Features.Commands.ClearCart;
using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Common;
using CartService.Tests.Infrastructure;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;

namespace CartService.IntegrationTests.Application.Features.Commands.ClearCart;

[Collection(DatabaseCollection.Name)]
public class ClearCartCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private async Task<Result> HandleAsync(ClearCartCommand command)
    {
        await using var context = Db.CreateContext();
        var handler = new ClearCartCommandHandler(context, Time);

        return await handler.Handle(command, CancellationToken.None);
    }

    [Fact]
    public async Task Handle_WhenCartHasItems_ShouldRemoveAllItemsAndPersist()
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
        cart!.Items.Should().BeEmpty();
        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(existing.Version + 1);
    }

    [Fact]
    public async Task Handle_WhenCartHasItems_ShouldDeleteItemRowsFromDatabase()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItems(3).Build());
        (await CountCartItemsAsync()).Should().Be(3);

        // Act
        await HandleAsync(new(buyerId));

        // Assert
        (await CountCartItemsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenCartHasSuspendedItems_ShouldRemoveThemToo()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder()
            .WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid())
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .Build());

        // Act
        var result = await HandleAsync(new(buyerId));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        (await ReadCartAsync(buyerId))!.Items.Should().BeEmpty();
        (await CountCartItemsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenCartIsCleared_ShouldKeepCartItself()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).WithMarket(Market.BY).WithItems(2).Build();
        await SeedCartAsync(existing);

        // Act
        await HandleAsync(new(buyerId));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        cart.Should().NotBeNull();
        cart!.Id.Should().Be(existing.Id);
        cart.Market.Should().Be(Market.BY);
        cart.CreatedAt.Should().Be(existing.CreatedAt);
    }

    [Fact]
    public async Task Handle_ShouldClearOnlyCartOfRequestedBuyer()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherBuyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItems(2).Build());
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherBuyerId).WithItems(3).Build());

        // Act
        await HandleAsync(new(buyerId));

        // Assert
        using var _ = new AssertionScope();
        (await ReadCartAsync(buyerId))!.Items.Should().BeEmpty();
        (await ReadCartAsync(otherBuyerId))!.Items.Should().HaveCount(3);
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
    public async Task Handle_WhenClearedTwice_ShouldApplyOnlyFirstCall()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).WithItems(2).Build();
        await SeedCartAsync(existing);
        await HandleAsync(new(buyerId));
        Time.Advance(TimeSpan.FromMinutes(1));

        // Act
        var second = await HandleAsync(new(buyerId));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        second.IsSuccess.Should().BeTrue();
        cart!.Version.Should().Be(existing.Version + 1);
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
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherBuyerId).WithItems(2).Build());

        // Act
        var result = await HandleAsync(new(Guid.NewGuid()));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartErrors.NotFound());
        (await ReadCartAsync(otherBuyerId))!.Items.Should().HaveCount(2);
    }
}