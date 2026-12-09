using CartService.Application.Interfaces.Data;
using CartService.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Results;

namespace CartService.Application.Features.Commands.RemoveUnavailableCartItems;

public sealed class RemoveUnavailableCartItemsCommandHandler(
    IAppDbContext context,
    TimeProvider timeProvider) : ICommandHandler<RemoveUnavailableCartItemsCommand>
{
    public async Task<Result> Handle(RemoveUnavailableCartItemsCommand request, CancellationToken cancellationToken)
    {
        var cart = await context.Carts
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.BuyerId == request.BuyerId, cancellationToken);

        if (cart == null)
            return CartErrors.NotFound();

        var result = cart.RemoveUnavailable(timeProvider.GetUtcNow());

        if (result.IsFailure)
            return result;

        await context.SaveChangesAsync(cancellationToken);

        return Result.Ok();
    }
}
