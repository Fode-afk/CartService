using CartService.Tests.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CartService.Tests.Infrastructure.Interceptors;

public sealed class InsertConflictingInventorySnapshotInterceptor(
    SqlServerFixture db, Guid variantId, int quantity, long version) : SaveChangesInterceptor
{
    private bool _done;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        if (!_done)
        {
            _done = true;
            await using var other = db.CreateContext();
            other.ProductVariantInventorySnapshots.Add(new ProductVariantInventorySnapshotBuilder()
                .WithVariantId(variantId).WithQuantity(quantity).WithVersion(version).Build());
            await other.SaveChangesAsync(ct);
        }

        return result;
    }
}