namespace CartService.Application.Messaging;

public sealed record SyncCartItemsMarketRequested(Guid ProductId);