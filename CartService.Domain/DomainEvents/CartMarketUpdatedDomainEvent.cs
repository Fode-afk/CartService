using CartService.Domain.Primitives;

namespace CartService.Domain.DomainEvents;

public sealed record CartMarketUpdatedDomainEvent(Guid BuyerId) : ICartCacheInvalidatingEvent;