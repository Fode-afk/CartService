namespace CartService.Domain.Snapshots;

public sealed record ProductVariantSnapshot(
    Guid ProductVariantId,
    Guid ProductId);