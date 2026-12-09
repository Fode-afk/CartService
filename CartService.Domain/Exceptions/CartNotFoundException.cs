using migApp.Shared.Domain.Exceptions;

namespace CartService.Domain.Exceptions;

public sealed class CartNotFoundException(Guid buyerId)
    : Exception($"Cart not found for user: {buyerId}"), IExpectedException;