using CartService.Domain.Snapshots;

namespace CartService.Tests.Common;

public sealed class ProductVariantSnapshotBuilder
{
    private Guid _variantId = Guid.NewGuid();
    private Guid _productId = Guid.NewGuid();
    private long _version = 5;
    private DateTimeOffset? _deletedAt;

    public ProductVariantSnapshotBuilder WithVariantId(Guid id) { _variantId = id; return this; }
    public ProductVariantSnapshotBuilder WithProductId(Guid id) { _productId = id; return this; }
    public ProductVariantSnapshotBuilder WithVersion(long version) { _version = version; return this; }
    public ProductVariantSnapshotBuilder DeletedAt(DateTimeOffset at) { _deletedAt = at; return this; }

    public ProductVariantSnapshot Build()
    {
        var snapshot = new ProductVariantSnapshot(_variantId, _productId, _version);

        if (_deletedAt is { } at)
            snapshot.TryMarkDeleted(at, _version + 1);

        return snapshot;
    }
}