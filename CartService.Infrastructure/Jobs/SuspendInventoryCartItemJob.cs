using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using CartService.Application.Interfaces.Metrics;
using CartService.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CartService.Infrastructure.Jobs;

internal sealed class SuspendInventoryCartItemJob(
    IAppDbContext context,
    ICartMetrics metrics,
    TimeProvider timeProvider) : ISuspendInventoryCartItemJob
{
    private const int BatchSize = 100;

    public async Task Execute(Guid variantId, CancellationToken cancellationToken = default)
    {
        var snapshot = await context.ProductVariantInventorySnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.ProductVariantId == variantId, cancellationToken);

        if (snapshot is null)
            return;

        var reason = SuspensionReason.OutOfStock;
        var lastId = Guid.Empty;

        while (true)
        {
            var carts = await context.Carts
                .Include(c => c.Items)
                .Where(c => c.Id > lastId && c.Items.Any(i => i.VariantId == variantId))
                .OrderBy(c => c.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);

            if (carts.Count == 0)
                break;

            lastId = carts[^1].Id;

            var now = timeProvider.GetUtcNow();
            var changedCount = 0;

            foreach (var cart in carts)
                if (cart.SetItemSuspension(variantId, reason, suspend: !snapshot.InStock, now))
                    changedCount++;

            if (changedCount > 0)
            {
                await context.SaveChangesAsync(cancellationToken);

                if (snapshot.InStock)
                    metrics.RecordCartItemsRestored(changedCount);
                else
                    metrics.RecordCartItemsSuspended(changedCount, reason.ToString());
            }

            context.ClearChangeTracker();

            if (carts.Count < BatchSize)
                break;
        }
    }
}
