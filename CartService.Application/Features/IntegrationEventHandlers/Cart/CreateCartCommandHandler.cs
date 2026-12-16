using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Application.Features.IntegrationEventHandlers.Cart;

public sealed record CreateCartCommand(Guid BuyerId, string Market) : IIntegrationCommand;

public sealed class CreateCartCommandHandler(
    IAppDbContext context,
    ICartMetrics metrics,
    ILogger<CreateCartCommandHandler> logger,
    TimeProvider timeProvider) : IIntegrationCommandHandler<CreateCartCommand>
{
    public async Task Handle(CreateCartCommand request, CancellationToken cancellationToken)
    {
        var existing = await context.Carts.FirstOrDefaultAsync(c => c.BuyerId == request.BuyerId, cancellationToken);

        if (existing is not null)
        {
            if (existing.MarkAsRegistered(timeProvider.GetUtcNow()))
                await context.SaveChangesAsync(cancellationToken);

            return;
        }

        var marketResult = Market.Create(request.Market);
        if (marketResult.IsFailure)
        {
            logger.LogWarning(
               "Failed to create Market from code {MarketCode}. Error: {Error}",
               request.Market,
               marketResult.Error);
            return;
        }

        var cart = Domain.Models.Cart.Create(
            request.BuyerId,
            marketResult.Value,
            isAnonymous: false,
            timeProvider.GetUtcNow());

        context.Carts.Add(cart);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            context.ClearChangeTracker();

            if (await context.Carts.AnyAsync(c => c.BuyerId == request.BuyerId, cancellationToken))
                return;

            throw;
        }

        metrics.RecordCartCreated();
    }
}