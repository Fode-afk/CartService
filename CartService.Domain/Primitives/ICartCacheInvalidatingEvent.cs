using migApp.Shared.Domain.Primitives;

namespace CartService.Domain.Primitives;

public interface ICartCacheInvalidatingEvent : IDomainEvent
{
    Guid BuyerId { get; }
}