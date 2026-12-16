using CartService.Domain.Snapshots;

namespace CartService.Tests.Common;

public sealed class ProductVariantInventorySnapshotBuilder
{
    private Guid _variantId = Guid.NewGuid();
    private int _quantity = 10;
    private DateTimeOffset _updatedAt = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private long _version = 5;
    private bool _deleted;

    public ProductVariantInventorySnapshotBuilder WithVariantId(Guid id) { _variantId = id; return this; }
    public ProductVariantInventorySnapshotBuilder WithQuantity(int value) { _quantity = value; return this; }
    public ProductVariantInventorySnapshotBuilder WithVersion(long version) { _version = version; return this; }
    public ProductVariantInventorySnapshotBuilder UpdatedAt(DateTimeOffset at) { _updatedAt = at; return this; }
    public ProductVariantInventorySnapshotBuilder Deleted() { _deleted = true; return this; }

    public ProductVariantInventorySnapshot Build()
    {
        var snapshot = new ProductVariantInventorySnapshot(
            _variantId, Qty.Of(_quantity), _updatedAt, _version);

        if (_deleted)
            snapshot.TryMarkDeleted(_updatedAt, _version + 1);

        return snapshot;
    }
}