using CartService.Application.Caching;
using CartService.Application.Dtos;
using CartService.Application.Interfaces.Data;
using CartService.Application.Mapping;
using CartService.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Results;
using ZiggyCreatures.Caching.Fusion;

namespace CartService.Application.Features.Queries.GetCart;

public sealed class GetCartQueryHandler(
    IAppDbContext context,
    IFusionCache cache) : IQueryHandler<GetCartQuery, CartDto>
{
    public async Task<Result<CartDto>> Handle(GetCartQuery request, CancellationToken cancellationToken)
    {
        var cartDto = await cache.GetOrSetAsync(
            CacheKeys.CartByBuyerId(request.BuyerId),
            async ct => await context.Carts
                .AsNoTracking()
                .Include(c => c.Items)
                .Where(c => c.BuyerId == request.BuyerId)
                .Select(c => c.ToDto())
                .FirstOrDefaultAsync(ct),
            token: cancellationToken);

        return cartDto is null
            ? CartErrors.NotFound()
            : cartDto;
    }
}