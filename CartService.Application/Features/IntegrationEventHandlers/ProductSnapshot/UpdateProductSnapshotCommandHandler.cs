using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Metrics;
using CartService.Application.Messaging;
using CartService.Domain.Exceptions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot;

public sealed record UpdateProductSnapshotCommand(
    Guid ProductId,
    bool IsVisiblePublicly,
    long Version) : IIntegrationCommand;

public sealed class UpdateProductSnapshotCommandHandler(
    IAppDbContext context,
    IPublishEndpoint publish,
    ICartMetrics metrics,
    TimeProvider timeProvider) : IIntegrationCommandHandler<UpdateProductSnapshotCommand>
{
    public async Task Handle(UpdateProductSnapshotCommand request, CancellationToken cancellationToken)
    {
        var snapshot = await context.ProductSnapshots
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.ProductId == request.ProductId, cancellationToken);

        if (snapshot is null)
        {
            metrics.RecordSnapshotNotFound("Product");
            throw new SnapshotNotFoundException("Product", request.ProductId);
        }

        if (snapshot.IsDeleted)
            return;

        var isVisiblePubliclyChanged = snapshot.IsVisiblePublicly != request.IsVisiblePublicly;

        var applied = snapshot.TryApply(
            request.IsVisiblePublicly,
            timeProvider.GetUtcNow(),
            request.Version);

        if (!applied)
        {
            metrics.RecordSnapshotOutdated(nameof(UpdateProductSnapshotCommand));
            return;
        }

        if (isVisiblePubliclyChanged)
            await publish.Publish(new SuspendProductCartItemsRequested(request.ProductId), cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
    }
}