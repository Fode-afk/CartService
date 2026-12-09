using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.Commands.ChangeCartItemQuantity;

public sealed record ChangeCartItemQuantityCommand(
    Guid BuyerId,
    Guid VariantId,
    int Quantity) : ICommand;