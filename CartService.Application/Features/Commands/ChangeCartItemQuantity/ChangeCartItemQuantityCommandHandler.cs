using CartService.Application.Interfaces.Data;
using CartService.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;

namespace CartService.Application.Features.Commands.ChangeCartItemQuantity;

public sealed class ChangeCartItemQuantityCommandHandler(
    IAppDbContext context,
    TimeProvider timeProvider) : ICommandHandler<ChangeCartItemQuantityCommand>
{
    public async Task<Result> Handle(ChangeCartItemQuantityCommand request, CancellationToken cancellationToken)
    {
        var cart = await context.Carts
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.BuyerId == request.BuyerId, cancellationToken);

        if (cart == null)
            return CartErrors.NotFound();

        var quantityResult = Quantity.Create(request.Quantity);

        if (quantityResult.IsFailure)
            return quantityResult;

        var now = timeProvider.GetUtcNow();

        if (quantityResult.Value.Value == 0)
        {
            var removed = cart.RemoveItem(request.VariantId, now);

            if (removed.IsFailure)
                return removed;

            await context.SaveChangesAsync(cancellationToken);

            return Result.Ok();
        }

        var productVariantInventorySnapshot = await context.ProductVariantInventorySnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProductVariantId == request.VariantId, cancellationToken);

        if (productVariantInventorySnapshot == null)
            return ProductVariantInventorySnapshotErrors.NotFound();

        var result = cart.ChangeQuantity(
            request.VariantId,
            quantityResult.Value,
            productVariantInventorySnapshot.AvailableQuantity,
            timeProvider.GetUtcNow());

        if (result.IsFailure)
            return result;

        await context.SaveChangesAsync(cancellationToken);

        return Result.Ok();
    }
}