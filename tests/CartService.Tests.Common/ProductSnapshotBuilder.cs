using CartService.Domain.Snapshots;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Tests.Common;

public sealed class ProductSnapshotBuilder
{
    private Guid _productId = Guid.NewGuid();
    private Guid _vendorId = Guid.NewGuid();
    private bool _isVisiblePublicly = true;
    private DateTimeOffset _updatedAt = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private long _version = 5;
    private List<Market>? _markets;
    private bool _deleted;

    public ProductSnapshotBuilder WithProductId(Guid id) { _productId = id; return this; }
    public ProductSnapshotBuilder WithVendorId(Guid id) { _vendorId = id; return this; }
    public ProductSnapshotBuilder Visible(bool value) { _isVisiblePublicly = value; return this; }
    public ProductSnapshotBuilder WithVersion(long version) { _version = version; return this; }
    public ProductSnapshotBuilder WithMarkets(params Market[] markets) { _markets = [.. markets]; return this; }
    public ProductSnapshotBuilder UpdatedAt(DateTimeOffset at) { _updatedAt = at; return this; }
    public ProductSnapshotBuilder Deleted() { _deleted = true; return this; }

    public ProductSnapshot Build()
    {
        var snapshot = new ProductSnapshot(_productId, _vendorId, _isVisiblePublicly, _updatedAt, _version);

        if (_markets is not null)
            snapshot.TryApply(_markets, _updatedAt, _version + 1);

        if (_deleted)
            snapshot.TryMarkDeleted(_updatedAt, snapshot.Version + 1);

        return snapshot;
    }
}