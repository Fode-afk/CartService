using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Metrics;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductVariantInventorySnapshot;

public sealed record DeleteProductVariantInventorySnapshotCommand(Guid ProductVariantId, long Version) : IIntegrationCommand;

public sealed class DeleteProductVariantInventorySnapshotCommandHandler(
    IAppDbContext context,
    ICartMetrics metrics,
    TimeProvider timeProvider) : IIntegrationCommandHandler<DeleteProductVariantInventorySnapshotCommand>
{
    public async Task Handle(DeleteProductVariantInventorySnapshotCommand request, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        var snapshot = await context.ProductVariantInventorySnapshots
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.ProductVariantId == request.ProductVariantId, cancellationToken);

        if (snapshot is null)
        {
            context.ProductVariantInventorySnapshots.Add(
                Domain.Snapshots.ProductVariantInventorySnapshot.CreateTombstone(request.ProductVariantId, now, request.Version));

            await context.SaveChangesAsync(cancellationToken);
            return;
        }

        if (snapshot.IsDeleted)
            return;

        if (!snapshot.TryMarkDeleted(now, request.Version))
        {
            metrics.RecordSnapshotOutdated(nameof(DeleteProductVariantInventorySnapshotCommand));
            return;
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}