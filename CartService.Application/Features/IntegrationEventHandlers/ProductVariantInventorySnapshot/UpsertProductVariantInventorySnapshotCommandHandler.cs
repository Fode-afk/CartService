using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Metrics;
using CartService.Application.Messaging;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductVariantInventorySnapshot;

public sealed record UpsertProductVariantInventorySnapshotCommand(
    Guid ProductVariantId,
    int AvailableQuantity,
    long Version) : IIntegrationCommand;

public sealed class UpsertProductVariantInventorySnapshotCommandHandler(
    IAppDbContext context,
    IPublishEndpoint publish,
    ICartMetrics metrics,
    ILogger<UpsertProductVariantInventorySnapshotCommandHandler> logger,
    TimeProvider timeProvider) : IIntegrationCommandHandler<UpsertProductVariantInventorySnapshotCommand>
{
    public async Task Handle(UpsertProductVariantInventorySnapshotCommand request, CancellationToken cancellationToken)
    {
        var quantityResult = Quantity.Create(request.AvailableQuantity);

        if (quantityResult.IsFailure)
        {
            logger.LogWarning(
                "Invalid quantity in {Command}: ProductVariantId={ProductVariantId}, Version={Version}, Quantity={Quantity}, Error={@Error}",
                nameof(UpsertProductVariantInventorySnapshotCommand),
                request.ProductVariantId,
                request.Version,
                request.AvailableQuantity,
                quantityResult.Error);
            return;
        }

        var now = timeProvider.GetUtcNow();

        var snapshot = await context.ProductVariantInventorySnapshots
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(b => b.ProductVariantId == request.ProductVariantId, cancellationToken);

        if (snapshot is null)
        {
            context.ProductVariantInventorySnapshots.Add(
                new Domain.Snapshots.ProductVariantInventorySnapshot(
                    request.ProductVariantId,
                    quantityResult.Value,
                    now,
                    request.Version));

            await context.SaveChangesAsync(cancellationToken);
            return;
        }

        if (snapshot.IsDeleted)
            return;

        var wasInStock = snapshot.InStock;

        var applied = snapshot.TryApply(
            quantityResult.Value,
            now,
            request.Version);

        if (!applied)
        {
            metrics.RecordSnapshotOutdated(nameof(UpsertProductVariantInventorySnapshotCommand));
            return;
        }

        if (wasInStock != snapshot.InStock)
            await publish.Publish(new SuspendInventoryCartItemRequested(request.ProductVariantId), cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
    }
}