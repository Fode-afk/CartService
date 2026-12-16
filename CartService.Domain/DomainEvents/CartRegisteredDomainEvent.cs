using CartService.Domain.Primitives;

namespace CartService.Domain.DomainEvents;

public sealed record CartRegisteredDomainEvent(Guid BuyerId) : ICartCacheInvalidatingEvent;