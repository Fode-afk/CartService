namespace CartService.Application.Messaging;

public sealed record SuspendProductCartItemsRequested(Guid ProductId);