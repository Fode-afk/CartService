using MediatR;

namespace CartService.Application.Features.IntegrationEventHandlers.Cart.UpdateCartMarket;

public sealed record UpdateCartMarketCommand(Guid BuyerId, string Market) : IRequest;