using CartService.Application.Interfaces.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot.AddProductSnapshot;

public sealed class AddProductSnapshotCommandHandler(
    IAppDbContext context,
    TimeProvider timeProvider) : IRequestHandler<AddProductSnapshotCommand>
{
    public async Task Handle(AddProductSnapshotCommand request, CancellationToken cancellationToken)
    {
        var exists = await context.ProductSnapshots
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

        await context.SaveChangesAsync(cancellationToken);
    }
}