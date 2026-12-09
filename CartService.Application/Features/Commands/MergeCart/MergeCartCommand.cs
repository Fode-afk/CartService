using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.Commands.MergeCart;

public sealed record MergeCartCommand(Guid AnonymousBuyerId, Guid UserId) : ICommand;