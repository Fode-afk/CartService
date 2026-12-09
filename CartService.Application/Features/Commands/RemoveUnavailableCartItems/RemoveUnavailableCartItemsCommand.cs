using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.Commands.RemoveUnavailableCartItems;

public sealed record RemoveUnavailableCartItemsCommand(Guid BuyerId) : ICommand;