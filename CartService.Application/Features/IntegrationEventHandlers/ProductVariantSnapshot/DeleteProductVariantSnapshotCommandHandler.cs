using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Metrics;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductVariantSnapshot;

public sealed record DeleteProductVariantSnapshotCommand(Guid ProductVariantId, long Version) : IIntegrationCommand;

public sealed class DeleteProductVariantSnapshotCommandHandler(
    IAppDbContext context,
    ICartMetrics metrics,
    TimeProvider timeProvider) : IIntegrationCommandHandler<DeleteProductVariantSnapshotCommand>
{
    public async Task Handle(DeleteProductVariantSnapshotCommand request, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        var snapshot = await context.ProductVariantSnapshots
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.ProductVariantId == request.ProductVariantId, cancellationToken);

        if (snapshot is null)
        {
            context.ProductVariantSnapshots.Add(
                Domain.Snapshots.ProductVariantSnapshot.CreateTombstone(
                    request.ProductVariantId, now, request.Version));

            await context.SaveChangesAsync(cancellationToken);
            return;
        }

        if (snapshot.IsDeleted)
            return;

        if (!snapshot.TryMarkDeleted(now, request.Version))
        {
            metrics.RecordSnapshotOutdated(nameof(DeleteProductVariantSnapshotCommand));
            return;
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}