using CartService.Application.Dtos;
using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.Queries.GetCart;

public sealed record GetCartQuery(Guid BuyerId) : IQuery<CartDto>;