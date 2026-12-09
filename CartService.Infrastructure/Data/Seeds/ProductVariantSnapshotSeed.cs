using CartService.Domain.Snapshots;

namespace CartService.Infrastructure.Data.Seeds;

internal static class ProductVariantSnapshotSeed
{
    public static readonly List<ProductVariantSnapshot> Data =
    [
        // T-Shirt
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000001"),
            Guid.Parse("10000000-0000-0000-0000-000000000001"),
            1
        ),
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000002"),
            Guid.Parse("10000000-0000-0000-0000-000000000001"),
            2
        ),

        // Hoodie
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000003"),
            Guid.Parse("10000000-0000-0000-0000-000000000002"),
            3
        ),
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000004"),
            Guid.Parse("10000000-0000-0000-0000-000000000002"),
            4
        ),

        // Sneakers
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000005"),
            Guid.Parse("10000000-0000-0000-0000-000000000003"),
            5
        ),
        new(
            Guid.Parse("30000000-0000-0000-0000-000000000006"),
            Guid.Parse("10000000-0000-0000-0000-000000000003"),
            6
        )
    ];
}
