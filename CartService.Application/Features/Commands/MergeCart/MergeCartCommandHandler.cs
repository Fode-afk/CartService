using CartService.Application.Interfaces.Data;
using CartService.Domain.Errors;
using CartService.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;
using static migApp.Shared.Results.ResultFactory;

namespace CartService.Application.Features.Commands.MergeCart;

public sealed class MergeCartCommandHandler(
    IAppDbContext context,
    TimeProvider timeProvider) : IRequestHandler<MergeCartCommand, IResult>
{
    public async Task<IResult> Handle(MergeCartCommand request, CancellationToken cancellationToken)
    {
        var userCart = await context.Carts
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.BuyerId == request.UserId, cancellationToken);

        var guestCart = await context.Carts
           .Include(c => c.Items)
           .FirstOrDefaultAsync(c => c.BuyerId == request.AnonymousBuyerId, cancellationToken);

        if (guestCart is null || guestCart.IsEmpty)
            return Ok();

        if (!guestCart.IsAnonymous)
            return Fail(CartErrors.NotAnonymous());

        if (guestCart.IsEmpty)
        {
            context.Carts.Remove(guestCart);
            await context.SaveChangesAsync(cancellationToken);
            return Ok();
        }

        var now = timeProvider.GetUtcNow();

        if (userCart is null)
        {
            userCart = Cart.Create(request.UserId, guestCart.Market, isAnonymous: false, now);
            context.Carts.Add(userCart);
        }

        var variantIds = guestCart.Items.Select(i => i.VariantId).ToList();
        var productIds = guestCart.Items.Select(i => i.ProductId).Distinct().ToList();

        var available = await context.ProductVariantInventorySnapshots
            .AsNoTracking()
            .Where(s => variantIds.Contains(s.ProductVariantId))
            .ToDictionaryAsync(s => s.ProductVariantId, s => s.AvailableQuantity, cancellationToken);

        var productMarkets = await context.ProductSnapshots
            .AsNoTracking()
            .Where(p => productIds.Contains(p.ProductId) && p.IsVisiblePublicly)
            .ToDictionaryAsync(p => p.ProductId, p => (IReadOnlyCollection<Market>)p.Markets, cancellationToken);

        userCart.Merge(
            guestCart.Items,
            available,
            productMarkets,
            now);

        context.Carts.Remove(guestCart);

        await context.SaveChangesAsync(cancellationToken);

        return Ok();
    }
}
