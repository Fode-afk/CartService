using CartService.Domain.Snapshots;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Infrastructure.Data.Seeds;

internal static class ProductVariantInventorySnapshotSeed
{
    public static readonly List<ProductVariantInventorySnapshot> Data =
    [
        // T-Shirt
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000001"),
            Quantity.Create(100).Value,
            DateTimeOffset.UtcNow,
            1),
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000002"),
            Quantity.Create(75).Value,
            DateTimeOffset.UtcNow,
            1),

        // Hoodie
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000003"),
            Quantity.Create(50).Value,
            DateTimeOffset.UtcNow,
            1),
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000004"),
            Quantity.Create(30).Value,
            DateTimeOffset.UtcNow,
            1),

        // Sneakers
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000005"),
            Quantity.Create(20).Value,
            DateTimeOffset.UtcNow,
            1),
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000006"),
            Quantity.Create(0).Value,
            DateTimeOffset.UtcNow,
            1)
    ];
}