using CartService.Tests.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CartService.Tests.Infrastructure.Interceptors;

public sealed class InsertConflictingVariantSnapshotInterceptor(
    SqlServerFixture db, Guid variantId, Guid productId, long? version = null) : SaveChangesInterceptor
{
    private bool _done;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        if (!_done)
        {
            _done = true;
            var builder = new ProductVariantSnapshotBuilder().WithVariantId(variantId).WithProductId(productId);
            if (version is { } v)
                builder.WithVersion(v);

            await using var other = db.CreateContext();
            other.ProductVariantSnapshots.Add(builder.Build());
            await other.SaveChangesAsync(ct);
        }

        return result;
    }
}