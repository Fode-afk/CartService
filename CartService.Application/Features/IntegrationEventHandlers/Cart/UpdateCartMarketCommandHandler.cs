using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Metrics;
using CartService.Domain.Enums;
using CartService.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Application.Features.IntegrationEventHandlers.Cart;

public sealed record UpdateCartMarketCommand(Guid BuyerId, string Market) : IIntegrationCommand;

public sealed class UpdateCartMarketCommandHandler(
    IAppDbContext context,
    ICartMetrics metrics,
    ILogger<UpdateCartMarketCommandHandler> logger,
    TimeProvider timeProvider) : IIntegrationCommandHandler<UpdateCartMarketCommand>
{
    public async Task Handle(UpdateCartMarketCommand request, CancellationToken cancellationToken)
    {
        var cart = await context.Carts
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.BuyerId == request.BuyerId, cancellationToken);

        if (cart == null)
        {
            metrics.RecordCartNotFound();
            throw new CartNotFoundException(request.BuyerId);
        }

        var marketResult = Market.Create(request.Market);
        if (marketResult.IsFailure)
        {
            logger.LogWarning(
                "Failed to create Market from code {MarketCode}. Error: {Error}",
                request.Market, marketResult.Error);
            return;
        }

        if (cart.Market == marketResult.Value)
            return;

        var productIds = cart.Items.Select(i => i.ProductId).Distinct().ToList();

        var productMarkets = await context.ProductSnapshots
            .AsNoTracking()
            .Where(p => productIds.Contains(p.ProductId))
            .ToDictionaryAsync(
                p => p.ProductId,
                p => (IReadOnlyCollection<Market>)p.Markets,
                cancellationToken);

        var reason = SuspensionReason.MarketUnavailable;

        var outcome = cart.UpdateMarket(marketResult.Value, productMarkets, reason, timeProvider.GetUtcNow());

        await context.SaveChangesAsync(cancellationToken);

        metrics.RecordCartItemsSuspended(outcome.Suspended, reason.ToString());
        metrics.RecordCartItemsRestored(outcome.Restored);
    }
}