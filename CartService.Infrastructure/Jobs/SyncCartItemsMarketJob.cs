using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using CartService.Application.Interfaces.Metrics;
using CartService.Domain.Enums;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Infrastructure.Jobs;

internal sealed class SyncCartItemsMarketJob(
    IAppDbContext context,
    ICartMetrics metrics,
    IOptions<SyncCartItemsMarketOptions> options,
    TimeProvider timeProvider) : ISyncCartItemsMarketJob
{
    [DisableConcurrentExecutionByArgument(argumentIndex: 0, timeoutInSeconds: 60 * 5)]
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [60, 300, 900])]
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
            var (loaded, last) = await SyncBatchAsync(productId, lastId, productMarkets, reason, cancellationToken);

            if (loaded < options.Value.BatchSize)
                break;

            lastId = last;
        }
    }

    private async Task<(int Loaded, Guid LastId)> SyncBatchAsync(
        Guid productId, 
        Guid afterId,
        IReadOnlyDictionary<Guid, IReadOnlyCollection<Market>> productMarkets,
        SuspensionReason reason, 
        CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var carts = await context.Carts
                    .Include(c => c.Items)
                    .Where(c => c.Id > afterId && c.Items.Any(i => i.ProductId == productId))
                    .OrderBy(c => c.Id)
                    .Take(options.Value.BatchSize)
                    .ToListAsync(ct);

                if (carts.Count == 0)
                    return (0, afterId);

                var now = timeProvider.GetUtcNow();
                int suspended = 0, restored = 0;

                foreach (var cart in carts)
                {
                    var outcome = cart.SyncMarketAvailability(productMarkets, reason, now);
                    suspended += outcome.Suspended;
                    restored += outcome.Restored;
                }

                if (suspended > 0 || restored > 0)
                {
                    await context.SaveChangesAsync(ct);

                    if (suspended > 0)
                        metrics.RecordCartItemsSuspended(suspended, reason.ToString());
                    if (restored > 0)
                        metrics.RecordCartItemsRestored(restored);
                }

                return (carts.Count, carts[^1].Id);
            }
            catch (DbUpdateConcurrencyException) when (attempt < options.Value.MaxConcurrencyAttempts) { }
            finally
            {
                context.ClearChangeTracker();
            }
        }
    }
}