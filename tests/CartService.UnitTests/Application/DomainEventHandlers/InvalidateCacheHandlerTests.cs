using CartService.Application.Caching;
using CartService.Application.Features.DomainEventHandlers;
using CartService.Domain.DomainEvents;
using FluentAssertions;
using FluentAssertions.Execution;
using ZiggyCreatures.Caching.Fusion;

namespace CartService.UnitTests.Application.DomainEventHandlers;

public class InvalidateCacheHandlerTests : IDisposable
{
    private readonly FusionCache _cache = new(new FusionCacheOptions());

    public void Dispose() => _cache.Dispose();

    private InvalidateCacheHandler<CartClearedDomainEvent> CreateHandler() => new(_cache);

    private async Task<bool> IsCachedAsync(Guid buyerId) =>
        (await _cache.TryGetAsync<string?>(CacheKeys.CartByBuyerId(buyerId))).HasValue;

    [Fact]
    public async Task Handle_ShouldRemoveCachedCartOfEventBuyer()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await _cache.SetAsync(CacheKeys.CartByBuyerId(buyerId), "cached");

        // Act
        await CreateHandler().Handle(new CartClearedDomainEvent(buyerId), CancellationToken.None);

        // Assert
        (await IsCachedAsync(buyerId)).Should().BeFalse();
    }

    [Fact]
    public async Task Handle_ShouldNotTouchCacheOfOtherBuyers()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        await _cache.SetAsync(CacheKeys.CartByBuyerId(buyerId), "cached");
        await _cache.SetAsync(CacheKeys.CartByBuyerId(otherId), "cached");

        // Act
        await CreateHandler().Handle(new CartClearedDomainEvent(buyerId), CancellationToken.None);

        // Assert
        using var _ = new AssertionScope();
        (await IsCachedAsync(buyerId)).Should().BeFalse();
        (await IsCachedAsync(otherId)).Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenCachedValueIsNull_ShouldRemoveIt()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await _cache.SetAsync<string?>(CacheKeys.CartByBuyerId(buyerId), null);

        // Act
        await CreateHandler().Handle(new CartClearedDomainEvent(buyerId), CancellationToken.None);

        // Assert
        (await IsCachedAsync(buyerId)).Should().BeFalse();
    }

    [Fact]
    public async Task Handle_WhenNothingIsCached_ShouldNotThrow()
    {
        // Act
        var act = () => CreateHandler().Handle(
            new CartClearedDomainEvent(Guid.NewGuid()), CancellationToken.None);

        // Assert
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Handle_CalledTwice_ShouldBeIdempotent()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await _cache.SetAsync(CacheKeys.CartByBuyerId(buyerId), "cached");
        var handler = CreateHandler();

        // Act
        await handler.Handle(new CartClearedDomainEvent(buyerId), CancellationToken.None);
        var second = () => handler.Handle(new CartClearedDomainEvent(buyerId), CancellationToken.None);

        // Assert
        await second.Should().NotThrowAsync();
        (await IsCachedAsync(buyerId)).Should().BeFalse();
    }
}