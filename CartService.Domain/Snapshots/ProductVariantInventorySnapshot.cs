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
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;
    public long Version { get; private set; } = version;

    public bool TryApply(Quantity availableQuantity, DateTimeOffset updatedAt, long version)
    {
        if (version <= Version)
            return false;

        AvailableQuantity = availableQuantity;
        UpdatedAt = updatedAt;
        Version = version;

        return true;
    }
}