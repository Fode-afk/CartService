using CartService.Domain.Primitives;

namespace CartService.Domain.DomainEvents;

public sealed record CartMergedDomainEvent(Guid BuyerId) : ICartCacheInvalidatingEvent;