namespace CartService.Domain.Snapshots;

public sealed class ProductVariantSnapshot(
    Guid productVariantId,
    Guid productId,
    long version)
{
    public Guid ProductVariantId { get; } = productVariantId;
    public Guid ProductId { get; } = productId;
    public long Version { get; private set; } = version;
    public DateTimeOffset? DeletedAt { get; private set; }
    public bool IsDeleted => DeletedAt is not null;

    public bool TryMarkDeleted(DateTimeOffset at, long version)
    {
        if (IsDeleted || version <= Version)
            return false;

        DeletedAt = at;
        Version = version;

        return true;
    }

    public static ProductVariantSnapshot CreateTombstone(Guid productVariantId, DateTimeOffset at, long version) =>
        new(productVariantId, Guid.Empty, version) { DeletedAt = at };
}