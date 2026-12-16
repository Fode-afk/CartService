using CartService.Tests.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CartService.Tests.Infrastructure.Interceptors;

public sealed class InsertConflictingProductSnapshotInterceptor(SqlServerFixture db, Guid productId)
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
            other.ProductSnapshots.Add(new ProductSnapshotBuilder()
                .WithProductId(productId).WithVendorId(Guid.NewGuid()).Build());
            await other.SaveChangesAsync(ct);
        }

        return result;
    }
}