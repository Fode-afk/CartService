using CartService.Domain.Snapshots;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Infrastructure.Data.Seeds;

internal static class ProductSnapshotSeed
{
    public static readonly List<ProductSnapshot> Data =
    [
        Create(
            "10000000-0000-0000-0000-000000000001",
            "20000000-0000-0000-0000-000000000001",
            [Market.BY]
        ),

        Create(
            "10000000-0000-0000-0000-000000000002",
            "20000000-0000-0000-0000-000000000001",
            [Market.US]
        ),

        Create(
            "10000000-0000-0000-0000-000000000003",
            "20000000-0000-0000-0000-000000000002",
            [Market.RU]
        )
    ];

    private static ProductSnapshot Create(
        string productId,
        string vendorId,
        List<Market> markets)
    {
        var snapshot = new ProductSnapshot(
            Guid.Parse(productId),
            Guid.Parse(vendorId),
            true,
            DateTimeOffset.UtcNow,
            1
        );

        snapshot.TryApply(markets, DateTimeOffset.UtcNow, 2);

        return snapshot;
    }
}