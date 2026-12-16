using migApp.Shared.Domain.ValueObjects;

namespace CartService.Domain.Snapshots;

public sealed class ProductSnapshot(
    Guid productId,
    Guid vendorId,
    bool isVisiblePublicly,
    DateTimeOffset updatedAt,
    long version)
{
    public Guid ProductId { get; } = productId;
    public Guid VendorId { get; } = vendorId;
    public bool IsVisiblePublicly { get; private set; } = isVisiblePublicly;
    public IReadOnlyList<Market> Markets { get; private set; } = [];
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;
    public long Version { get; private set; } = version;
    public bool IsDeleted { get; private set; } = false;

    public bool TryApply(bool isVisiblePublicly, DateTimeOffset updatedAt, long version)
    {
        if (IsDeleted || version <= Version)
            return false;

        IsVisiblePublicly = isVisiblePublicly;
        UpdatedAt = updatedAt;
        Version = version;

        return true;
    }

    public bool TryApply(IReadOnlyCollection<Market> markets, DateTimeOffset updatedAt, long version)
    {
        if (IsDeleted || version <= Version)
            return false;

        Markets = [..markets];
        UpdatedAt = updatedAt;
        Version = version;

        return true;
    }

    public bool TryMarkDeleted(DateTimeOffset at, long version)
    {
        if (IsDeleted || version <= Version)
            return false;

        IsDeleted = true;
        IsVisiblePublicly = false;
        UpdatedAt = at;
        Version = version;

        return true;
    }

    public static ProductSnapshot CreateTombstone(Guid productId, DateTimeOffset at, long version) =>
        new(productId, vendorId: Guid.Empty, isVisiblePublicly: false, at, version) { IsDeleted = true };
}