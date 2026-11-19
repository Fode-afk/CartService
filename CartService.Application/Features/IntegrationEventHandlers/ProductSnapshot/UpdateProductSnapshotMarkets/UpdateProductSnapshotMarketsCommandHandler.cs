using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using CartService.Application.Interfaces.Metrics;
using CartService.Domain.Exceptions;
using Hangfire;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot.UpdateProductSnapshotMarkets;

public sealed class UpdateProductSnapshotMarketsCommandHandler(
    IAppDbContext context,
    IBackgroundJobClient backgroundJobClient,
    ICartMetrics metrics,
    ILogger<UpdateProductSnapshotMarketsCommandHandler> logger,
    TimeProvider timeProvider) : IRequestHandler<UpdateProductSnapshotMarketsCommand>
{
    public async Task Handle(UpdateProductSnapshotMarketsCommand request, CancellationToken cancellationToken)
    {
        var snapshot = await context.ProductSnapshots
            .FirstOrDefaultAsync(p => p.ProductId == request.ProductId, cancellationToken);

        if (snapshot is null)
        {
            metrics.RecordSnapshotNotFound("Product");
            throw new SnapshotNotFoundException("Product", request.ProductId);
        }

        if (request.Version <= snapshot.Version)
        {
            metrics.RecordSnapshotOutdated(nameof(UpdateProductSnapshotMarketsCommand));
            return;
        }

        List<Market> markets = [];

        foreach (var marketCode in request.Markets)
        {
            var marketResult = Market.Create(marketCode);

            if (marketResult.IsFailure)
            {
                logger.LogWarning(
                   "Failed to create Market from code {MarketCode}. Error: {Error}",
                   marketCode,
                   marketResult.Error);
                return;
            }

            markets.Add(marketResult.Value);
        }

        var changed = !snapshot.Markets.ToHashSet().SetEquals(markets);

        await using var transaction = await context.BeginTransactionAsync(cancellationToken);

        snapshot.Markets = markets;
        snapshot.UpdatedAt = timeProvider.GetUtcNow();
        snapshot.Version = request.Version;

        await context.SaveChangesAsync(cancellationToken);

        if (changed)
            backgroundJobClient.Enqueue<ISyncCartItemsMarketJob>(
                job => job.Execute(request.ProductId, CancellationToken.None));

        await transaction.CommitAsync(cancellationToken);
    }
}