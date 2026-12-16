using CartService.Application.Interfaces.Data;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Application.Messaging;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot;

public sealed record AddProductSnapshotCommand(
    Guid ProductId,
    Guid VendorId,
    bool IsVisiblePublicly,
    long Version) : IIntegrationCommand;

public sealed class AddProductSnapshotCommandHandler(
    IAppDbContext context,
    TimeProvider timeProvider) : IIntegrationCommandHandler<AddProductSnapshotCommand>
{
    public async Task Handle(AddProductSnapshotCommand request, CancellationToken cancellationToken)
    {
        var exists = await context.ProductSnapshots
            .IgnoreQueryFilters()
            .AnyAsync(x => x.ProductId == request.ProductId, cancellationToken);

        if (exists)
            return;

        var product = new Domain.Snapshots.ProductSnapshot(
            request.ProductId,
            request.VendorId,
            request.IsVisiblePublicly,
            timeProvider.GetUtcNow(),
            request.Version);


        context.ProductSnapshots.Add(product);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            context.ClearChangeTracker();

            if (await context.ProductSnapshots
                .IgnoreQueryFilters()
                .AnyAsync(x => x.ProductId == request.ProductId, cancellationToken))
                return;

            throw;
        }
    }
}