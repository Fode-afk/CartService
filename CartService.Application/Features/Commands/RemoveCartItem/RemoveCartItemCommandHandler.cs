using CartService.Application.Interfaces.Data;
using CartService.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Results;

namespace CartService.Application.Features.Commands.RemoveCartItem;

public sealed class RemoveCartItemCommandHandler(
    IAppDbContext context,
    TimeProvider timeProvider) : ICommandHandler<RemoveCartItemCommand>
{
    public async Task<Result> Handle(RemoveCartItemCommand request, CancellationToken cancellationToken)
    {
        var cart = await context.Carts
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.BuyerId == request.BuyerId, cancellationToken);

        if (cart == null)
            return CartErrors.NotFound();

        var result = cart.RemoveItem(request.VariantId, timeProvider.GetUtcNow());

        if (result.IsFailure)
            return result.Error == CartItemErrors.NotFound()
                ? Result.Ok()
                : result;

        await context.SaveChangesAsync(cancellationToken);

        return Result.Ok();
    }
}
