using CartService.Domain.Snapshots;

namespace CartService.Infrastructure.Data.Seeds;

internal static class ProductVariantSnapshotSeed
{
    public static readonly List<ProductVariantSnapshot> Data =
    [
        // T-Shirt
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000001"),
            Guid.Parse("10000000-0000-0000-0000-000000000001")
        ),
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000002"),
            Guid.Parse("10000000-0000-0000-0000-000000000001")
        ),

        // Hoodie
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000003"),
            Guid.Parse("10000000-0000-0000-0000-000000000002")
        ),
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000004"),
            Guid.Parse("10000000-0000-0000-0000-000000000002")
        ),

        // Sneakers
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000005"),
            Guid.Parse("10000000-0000-0000-0000-000000000003")
        ),
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000006"),
            Guid.Parse("10000000-0000-0000-0000-000000000003")
        )
    ];
}
