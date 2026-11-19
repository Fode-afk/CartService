using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using CartService.Application.Interfaces.Metrics;
using CartService.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Infrastructure.Jobs;

internal sealed class SyncCartItemsMarketJob(
    IAppDbContext context,
    ICartMetrics metrics,
    TimeProvider timeProvider) : ISyncCartItemsMarketJob
{
    private const int BatchSize = 100;

    public async Task Execute(Guid productId, CancellationToken cancellationToken = default)
    {
        var snapshot = await context.ProductSnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProductId == productId, cancellationToken);

        if (snapshot is null)
            return;

        var productMarkets = new Dictionary<Guid, IReadOnlyCollection<Market>>
        {
            [productId] = snapshot.Markets
        };

        var reason = SuspensionReason.MarketUnavailable;
        var lastId = Guid.Empty;

        while (true)
        {
            var carts = await context.Carts
                .Include(c => c.Items)
                .Where(c => c.Id > lastId && c.Items.Any(i => i.ProductId == productId))
                .OrderBy(c => c.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);

            if (carts.Count == 0)
                break;

            lastId = carts[^1].Id;

            var now = timeProvider.GetUtcNow();
            var suspended = 0;
            var restored = 0;

            foreach (var cart in carts)
            {
                var outcome = cart.SyncMarketAvailability(productMarkets, reason, now);

                suspended += outcome.Suspended;
                restored += outcome.Restored;
            }

            if (suspended > 0 || restored > 0)
            {
                await context.SaveChangesAsync(cancellationToken);

                metrics.RecordCartItemsSuspended(suspended, reason.ToString());
                metrics.RecordCartItemsRestored(restored);
            }

            context.ClearChangeTracker();

            if (carts.Count < BatchSize)
                break;
        }
    }
}
