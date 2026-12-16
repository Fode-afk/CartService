using CartService.Domain.Snapshots;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CartService.Tests.Infrastructure.Interceptors;

public sealed class InsertConflictingVariantTombstoneInterceptor(SqlServerFixture db, Guid variantId)
    : SaveChangesInterceptor
{
    private bool _done;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        if (!_done)
        {
            _done = true;
            await using var other = db.CreateContext();
            other.ProductVariantSnapshots.Add(
                ProductVariantSnapshot.CreateTombstone(variantId, DateTimeOffset.UtcNow, version: 7));
            await other.SaveChangesAsync(ct);
        }

        return result;
    }
}