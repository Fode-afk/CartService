using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.Commands.ClearCart;

public sealed record ClearCartCommand(Guid BuyerId) : ICommand;