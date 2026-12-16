using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using CartService.Application.Interfaces.Metrics;
using CartService.Domain.Enums;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CartService.Infrastructure.Jobs;

internal sealed class SuspendInventoryCartItemJob(
    IAppDbContext context,
    ICartMetrics metrics,
    IOptions<SuspendInventoryCartItemOptions> options,
    TimeProvider timeProvider) : ISuspendInventoryCartItemJob
{
    [DisableConcurrentExecutionByArgument(argumentIndex: 0, timeoutInSeconds: 60 * 5)]
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [60, 300, 900])]
    public async Task Execute(Guid variantId, CancellationToken cancellationToken = default)
    {
        var snapshot = await context.ProductVariantInventorySnapshots
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.ProductVariantId == variantId, cancellationToken);

        if (snapshot is null)
            return;

        var suspend = snapshot.IsDeleted || !snapshot.InStock;
        var reason = SuspensionReason.OutOfStock;
        var lastId = Guid.Empty;

        while (true)
        {
            var (loaded, last) = await SyncBatchAsync(variantId, lastId, suspend, reason, cancellationToken);

            if (loaded < options.Value.BatchSize)
                break;

            lastId = last;
        }
    }

    private async Task<(int Loaded, Guid LastId)> SyncBatchAsync(
        Guid variantId, Guid afterId, bool suspend, SuspensionReason reason, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var carts = await context.Carts
                    .Include(c => c.Items)
                    .Where(c => c.Id > afterId && c.Items.Any(i => i.VariantId == variantId))
                    .OrderBy(c => c.Id)
                    .Take(options.Value.BatchSize)
                    .ToListAsync(ct);

                if (carts.Count == 0)
                    return (0, afterId);

                var now = timeProvider.GetUtcNow();
                var changed = 0;

                foreach (var cart in carts)
                    if (cart.SetItemSuspension(variantId, reason, suspend, now))
                        changed++;

                if (changed > 0)
                {
                    await context.SaveChangesAsync(ct);

                    if (suspend)
                        metrics.RecordCartItemsSuspended(changed, reason.ToString());
                    else
                        metrics.RecordCartItemsRestored(changed);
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