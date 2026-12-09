using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.Commands.RemoveCartItem;

public sealed record RemoveCartItemCommand(
    Guid BuyerId,
    Guid VariantId) : ICommand;