using MediatR;

namespace CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot.UpdateProductSnapshotMarkets;

public sealed record UpdateProductSnapshotMarketsCommand(
    Guid ProductId,
    IReadOnlyList<string> Markets,
    long Version) : IRequest;