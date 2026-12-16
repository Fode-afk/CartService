using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Metrics;
using CartService.Application.Messaging;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot;

public sealed record DeleteProductSnapshotCommand(Guid ProductId, long Version) : IIntegrationCommand;

public sealed class DeleteProductSnapshotCommandHandler(
    IAppDbContext context,
    IPublishEndpoint publish,
    ICartMetrics metrics,
    TimeProvider timeProvider) : IIntegrationCommandHandler<DeleteProductSnapshotCommand>
{
    public async Task Handle(DeleteProductSnapshotCommand request, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        var snapshot = await context.ProductSnapshots
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.ProductId == request.ProductId, cancellationToken);

        if (snapshot is null)
        {
            context.ProductSnapshots.Add(
               Domain.Snapshots.ProductSnapshot.CreateTombstone(
                   request.ProductId, now, request.Version));

            await context.SaveChangesAsync(cancellationToken);
            return;
        }

        if (snapshot.IsDeleted)
            return;

        if (!snapshot.TryMarkDeleted(now, request.Version))
        {
            metrics.RecordSnapshotOutdated(nameof(DeleteProductSnapshotCommand));
            return;
        }

        await publish.Publish(new SuspendProductCartItemsRequested(request.ProductId), cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }
}