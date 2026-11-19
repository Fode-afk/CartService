using CartService.Application.Caching;
using CartService.Domain.Primitives;
using migApp.Shared.Domain.Primitives;
using ZiggyCreatures.Caching.Fusion;

namespace CartService.Application.Features.DomainEventHandlers;

public sealed class InvalidateCacheHandler<TEvent>(IFusionCache cache) : IPostCommitDomainEventHandler<TEvent>
    where TEvent : ICartCacheInvalidatingEvent
{
    public async Task Handle(TEvent notification, CancellationToken cancellationToken) =>
        await cache.RemoveAsync(CacheKeys.CartByBuyerId(notification.BuyerId), token: cancellationToken);
}