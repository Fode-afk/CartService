using CartService.Application.Interfaces.Data;
using CartService.Domain.Errors;
using CartService.Domain.Models;
using CartService.Domain.ValueObjects;
using MediatR;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;
using static migApp.Shared.Results.ResultFactory;

namespace CartService.Application.Features.Commands.AddCartItem;

public sealed class AddCartItemCommandHandler(
    IAppDbContext context,
    TimeProvider timeProvider) : IRequestHandler<AddCartItemCommand, IResult>
{
    public async Task<IResult> Handle(AddCartItemCommand request, CancellationToken cancellationToken)
    {
        var quantityResult = Quantity.Create(request.Quantity);

        if (quantityResult.IsFailure)
            return quantityResult;

        var cart = await context.Carts
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.BuyerId == request.BuyerId, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var isNewCart = cart is null;

        if (cart == null)
        {
            var marketResult = Market.Create(request.Market);
            if (marketResult.IsFailure)
                return marketResult;

            cart = Cart.Create(request.BuyerId, marketResult.Value, isAnonymous: true, now);
            context.Carts.Add(cart);
        }

        var variantSnapshot = await context.ProductVariantSnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.ProductVariantId == request.VariantId, cancellationToken);

        if (variantSnapshot == null)
            return Fail(ProductVariantSnapshotErrors.NotFound());

        var productSnapshot = await context.ProductSnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProductId == variantSnapshot.ProductId, cancellationToken);

        if (productSnapshot == null || !productSnapshot.IsVisiblePublicly)
            return Fail(ProductSnapshotErrors.NotFound());

        var productVariantInventorySnapshot = await context.ProductVariantInventorySnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProductVariantId == request.VariantId, cancellationToken);

        if (productVariantInventorySnapshot == null)
            return Fail(ProductVariantInventorySnapshotErrors.NotFound());

        var result = cart.AddItem(
            request.VariantId,
            productSnapshot.ProductId,
            productSnapshot.Markets,
            productSnapshot.VendorId,
            quantityResult.Value,
            productVariantInventorySnapshot.AvailableQuantity,
            now);

        if (result.IsFailure)
            return result;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (isNewCart)
        {
            return Fail(CartErrors.Conflict());
        }

        return Ok();
    }
}