using CartService.Application.Interfaces.Data;
using CartService.Domain.Errors;
using CartService.Domain.Models;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;

namespace CartService.Application.Features.Commands.MergeCart;

public sealed class MergeCartCommandHandler(
    IAppDbContext context,
    TimeProvider timeProvider) : ICommandHandler<MergeCartCommand>
{
    public async Task<Result> Handle(MergeCartCommand request, CancellationToken cancellationToken)
    {
        if (request.AnonymousBuyerId == request.UserId)
            return Result.Ok();

        var guestCart = await context.Carts
           .Include(c => c.Items)
           .FirstOrDefaultAsync(c => c.BuyerId == request.AnonymousBuyerId, cancellationToken);

        if (guestCart is null)
            return Result.Ok();

        if (!guestCart.IsAnonymous)
            return CartErrors.NotAnonymous();

        if (guestCart.IsEmpty)
        {
            guestCart.MarkDeleted();
            context.Carts.Remove(guestCart);
            await context.SaveChangesAsync(cancellationToken);
            return Result.Ok();
        }

        var userCart = await context.Carts
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.BuyerId == request.UserId, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var isNewUserCart = userCart is null;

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

        guestCart.MarkDeleted();
        context.Carts.Remove(guestCart);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (isNewUserCart)
        {
            return CartErrors.Conflict();
        }

        return Result.Ok();
    }
}
