using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Metrics;
using CartService.Domain.Enums;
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
        var marketResult = Market.Create(request.Market);
        if (marketResult.IsFailure)
        {
            logger.LogWarning(
                "Failed to create Market from code {MarketCode}. Error: {Error}",
                request.Market, marketResult.Error);
            return;
        }

        var market = marketResult.Value;
        var now = timeProvider.GetUtcNow();

        var cart = await context.Carts
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.BuyerId == request.BuyerId, cancellationToken);

        if (cart is null)
        {
            cart = Domain.Models.Cart.Create(request.BuyerId, market, isAnonymous: false, now);
            context.Carts.Add(cart);

            await context.SaveChangesAsync(cancellationToken);

            metrics.RecordCartCreated();
            return;
        }

        if (cart.Market == market)
            return;

        var productIds = cart.Items.Select(i => i.ProductId).Distinct().ToList();

        var productMarkets = await context.ProductSnapshots
            .AsNoTracking()
            .Where(p => productIds.Contains(p.ProductId) && p.IsVisiblePublicly)
            .ToDictionaryAsync(
                p => p.ProductId,
                p => (IReadOnlyCollection<Market>)p.Markets,
                cancellationToken);

        var reason = SuspensionReason.MarketUnavailable;

        var outcome = cart.UpdateMarket(market, productMarkets, reason, timeProvider.GetUtcNow());

        await context.SaveChangesAsync(cancellationToken);

        if (outcome.Restored > 0)
            metrics.RecordCartItemsRestored(outcome.Restored);

        if (outcome.Suspended > 0)
            metrics.RecordCartItemsSuspended(outcome.Suspended, reason.ToString());
    }
}