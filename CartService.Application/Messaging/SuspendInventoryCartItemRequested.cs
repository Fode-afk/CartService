namespace CartService.Application.Messaging;

public sealed record SuspendInventoryCartItemRequested(Guid ProductVariantId);