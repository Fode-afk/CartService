using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using CartService.Application.Interfaces.Metrics;
using CartService.Domain.Enums;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CartService.Infrastructure.Jobs;

internal sealed class SuspendProductCartItemsJob(
    IAppDbContext context,
    ICartMetrics metrics,
    IOptions<SuspendProductCartItemsOptions> options,
    TimeProvider timeProvider) : ISuspendProductCartItemsJob
{
    [DisableConcurrentExecutionByArgument(argumentIndex: 0, timeoutInSeconds: 60 * 5)]
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [60, 300, 900])]
    public async Task Execute(Guid productId, CancellationToken cancellationToken = default)
    {
        var snapshot = await context.ProductSnapshots
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProductId == productId, cancellationToken);

        if (snapshot is null)
            return;

        var suspend = snapshot.IsDeleted || !snapshot.IsVisiblePublicly;
        var reason = SuspensionReason.Unpublished;
        var lastId = Guid.Empty;

        while (true)
        {
            var (loaded, last) = await SyncBatchAsync(productId, lastId, suspend, reason, cancellationToken);

            if (loaded < options.Value.BatchSize)
                break;

            lastId = last;
        }
    }

    private async Task<(int Loaded, Guid LastId)> SyncBatchAsync(
        Guid productId, Guid afterId, bool suspend, SuspensionReason reason, CancellationToken ct)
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
                var changed = 0;

                foreach (var cart in carts)
                    changed += cart.SetProductItemsSuspension(productId, reason, suspend, now);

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