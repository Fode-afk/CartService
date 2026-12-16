using CartService.Application.Caching;
using CartService.Application.Dtos;
using CartService.Application.Features.Queries.GetCart;
using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Common;
using CartService.Tests.Infrastructure;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Results;
using ZiggyCreatures.Caching.Fusion;

namespace CartService.IntegrationTests.Application.Features.Queries.GetCart;

[Collection(DatabaseCollection.Name)]
public class GetCartQueryHandlerTests(SqlServerFixture db) : HandlerTestBase(db), IDisposable
{
    private readonly FusionCache _cache = new(new FusionCacheOptions());

    public new void Dispose() => _cache.Dispose();

    private async Task<Result<CartDto>> HandleAsync(Guid buyerId)
    {
        await using var context = Db.CreateContext();
        var handler = new GetCartQueryHandler(context, _cache);

        return await handler.Handle(new GetCartQuery(buyerId), CancellationToken.None);
    }

    private async Task ClearCartInDbAsync(Guid buyerId)
    {
        await using var context = Db.CreateContext();
        var cart = await context.Carts.Include(c => c.Items).SingleAsync(c => c.BuyerId == buyerId);
        cart.Clear(Now);
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task Handle_WhenCartExists_ShouldReturnItsDtoWithItems()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 3, variantId)
            .WithItem(Guid.NewGuid(), 1)
            .Build());

        // Act
        var result = await HandleAsync(buyerId);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        result.Value.BuyerId.Should().Be(buyerId);
        result.Value.Items.Should().HaveCount(2);
        result.Value.Items.Single(i => i.VariantId == variantId).Quantity.Should().Be(3);
    }

    [Fact]
    public async Task Handle_WhenCartIsEmpty_ShouldReturnDtoWithoutItems()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).Build());

        // Act
        var result = await HandleAsync(buyerId);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        result.Value.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenItemIsSuspended_ShouldReportItAsUnavailable()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var suspendedVariant = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid())
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, 1, suspendedVariant)
            .Build());

        // Act
        var result = await HandleAsync(buyerId);

        // Assert
        using var _ = new AssertionScope();
        result.Value.Items.Single(i => i.VariantId == suspendedVariant).IsAvailable.Should().BeFalse();
        result.Value.Items.Count(i => i.IsAvailable).Should().Be(1);
    }

    [Fact]
    public async Task Handle_ShouldReturnOnlyCartOfRequestedBuyer()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItems(1).Build());
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherId).WithItems(3).Build());

        // Act
        var result = await HandleAsync(buyerId);

        // Assert
        using var _ = new AssertionScope();
        result.Value.BuyerId.Should().Be(buyerId);
        result.Value.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task Handle_WhenBuyerHasNoCart_ShouldReturnNotFound()
    {
        var result = await HandleAsync(Guid.NewGuid());

        result.Error.Should().Be(CartErrors.NotFound());
    }

    [Fact]
    public async Task Handle_ShouldNotCreateCartOrChangeAnythingInDatabase()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid()).Build();
        await SeedCartAsync(existing);

        // Act
        await HandleAsync(buyerId);
        await HandleAsync(Guid.NewGuid());

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        cart!.Version.Should().Be(existing.Version);
        (await CountCartsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Handle_ShouldStoreCartDtoInCacheUnderBuyerKey()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid()).Build());

        // Act
        await HandleAsync(buyerId);

        // Assert
        var cached = await _cache.TryGetAsync<CartDto>(CacheKeys.CartByBuyerId(buyerId));
        cached.HasValue.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenCalledTwice_ShouldServeSecondCallFromCache()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItems(2).Build());
        await HandleAsync(buyerId);
        await ClearCartInDbAsync(buyerId);

        // Act
        var result = await HandleAsync(buyerId);

        // Assert
        result.Value.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task Handle_AfterCacheKeyIsRemoved_ShouldReturnFreshData()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItems(2).Build());
        await HandleAsync(buyerId);
        await ClearCartInDbAsync(buyerId);

        // Act
        await _cache.RemoveAsync(CacheKeys.CartByBuyerId(buyerId));
        var result = await HandleAsync(buyerId);

        // Assert
        result.Value.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ShouldNotShareCacheBetweenBuyers()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItems(1).Build());
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherId).WithItems(3).Build());

        // Act
        await HandleAsync(buyerId);
        var other = await HandleAsync(otherId);

        // Assert
        other.Value.Items.Should().HaveCount(3);
    }
}