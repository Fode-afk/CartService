using MediatR;
using migApp.Shared.Results;

namespace CartService.Application.Features.Commands.MergeCart;

public sealed record MergeCartCommand(Guid AnonymousBuyerId, Guid UserId) : IRequest<IResult>;