using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Metrics;
using CartService.Application.Messaging;
using CartService.Domain.Exceptions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot;

public sealed record UpdateProductSnapshotMarketsCommand(
    Guid ProductId,
    IReadOnlyList<string> Markets,
    long Version) : IIntegrationCommand;

public sealed class UpdateProductSnapshotMarketsCommandHandler(
    IAppDbContext context,
    IPublishEndpoint publish,
    ICartMetrics metrics,
    ILogger<UpdateProductSnapshotMarketsCommandHandler> logger,
    TimeProvider timeProvider) : IIntegrationCommandHandler<UpdateProductSnapshotMarketsCommand>
{
    public async Task Handle(UpdateProductSnapshotMarketsCommand request, CancellationToken cancellationToken)
    {
        List<Market> markets = [];

        foreach (var marketCode in request.Markets)
        {
            var marketResult = Market.Create(marketCode);

            if (marketResult.IsFailure)
            {
                logger.LogWarning(
                    "Skipping unknown market {MarketCode} for product {ProductId}. Error: {Error}",
                    marketCode, request.ProductId, marketResult.Error);
                continue;
            }

            markets.Add(marketResult.Value);
        }

        markets = [.. markets.Distinct()];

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

        var changed = !snapshot.Markets.ToHashSet().SetEquals(markets);

        var applied = snapshot.TryApply(
            markets,
            timeProvider.GetUtcNow(),
            request.Version);

        if (!applied)
        {
            metrics.RecordSnapshotOutdated(nameof(UpdateProductSnapshotMarketsCommand));
            return;
        }

        if (changed)
            await publish.Publish(new SyncCartItemsMarketRequested(request.ProductId), cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
    }
}