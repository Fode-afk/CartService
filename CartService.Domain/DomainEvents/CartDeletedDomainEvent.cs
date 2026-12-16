using CartService.Domain.Primitives;

namespace CartService.Domain.DomainEvents;

public sealed record CartDeletedDomainEvent(Guid BuyerId) : ICartCacheInvalidatingEvent;