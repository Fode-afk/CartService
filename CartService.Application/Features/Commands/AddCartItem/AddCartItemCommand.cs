using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.Commands.AddCartItem;

public sealed record AddCartItemCommand(
    Guid BuyerId,
    Guid VariantId,
    int Quantity,
    string Market) : ICommand;