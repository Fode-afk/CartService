using migApp.Shared.Domain.ValueObjects;

namespace CartService.Domain.Snapshots;

public sealed class ProductVariantInventorySnapshot(
    Guid productVariantId,
    Quantity availableQuantity,
    DateTimeOffset updatedAt,
    long version)
{
    public Guid ProductVariantId { get; } = productVariantId;
    public Quantity AvailableQuantity { get; private set; } = availableQuantity;
    public bool InStock => AvailableQuantity.Value > 0;
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;
    public long Version { get; private set; } = version;
    public bool IsDeleted { get; private set; } = false;

    public bool TryApply(Quantity availableQuantity, DateTimeOffset updatedAt, long version)
    {
        if (IsDeleted || version <= Version)
            return false;

        AvailableQuantity = availableQuantity;
        UpdatedAt = updatedAt;
        Version = version;

        return true;
    }

    public bool TryMarkDeleted(DateTimeOffset at, long version)
    {
        if (version <= Version)
            return false;

        IsDeleted = true;
        AvailableQuantity = Quantity.Create(0).Value;
        UpdatedAt = at;
        Version = version;

        return true;
    }

    public static ProductVariantInventorySnapshot CreateTombstone(Guid productVariantId, DateTimeOffset at, long version) =>
        new(productVariantId, Quantity.Create(0).Value, at, version) { IsDeleted = true };
}