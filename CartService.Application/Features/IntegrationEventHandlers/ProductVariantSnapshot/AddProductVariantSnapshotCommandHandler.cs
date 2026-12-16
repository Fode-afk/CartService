using CartService.Application.Interfaces.Data;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductVariantSnapshot;

public sealed record AddProductVariantSnapshotCommand(
    Guid ProductVariantId,
    Guid ProductId,
    long Version) : IIntegrationCommand;

public sealed class AddProductVariantSnapshotCommandHandler(IAppDbContext context) : IIntegrationCommandHandler<AddProductVariantSnapshotCommand>
{
    public async Task Handle(AddProductVariantSnapshotCommand request, CancellationToken cancellationToken)
    {
        var exists = await context.ProductVariantSnapshots
            .IgnoreQueryFilters()
            .AnyAsync(x => x.ProductVariantId == request.ProductVariantId, cancellationToken);

        if (exists)
            return;

        context.ProductVariantSnapshots.Add(
            new Domain.Snapshots.ProductVariantSnapshot(
                request.ProductVariantId,
                request.ProductId, 
                request.Version));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            context.ClearChangeTracker();

            if (await context.ProductVariantSnapshots
                .IgnoreQueryFilters()
                .AnyAsync(x => x.ProductVariantId == request.ProductVariantId, cancellationToken))
                return;

            throw;
        }
    }
}