using CartService.Tests.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CartService.Tests.Infrastructure.Interceptors;

public sealed class InsertConflictingCartInterceptor(SqlServerFixture db, Guid buyerId)
    : SaveChangesInterceptor
{
    private bool _done;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (!_done)
        {
            _done = true;
            await using var other = db.CreateContext();
            other.Carts.Add(new CartBuilder().WithBuyerId(buyerId).Build());
            await other.SaveChangesAsync(cancellationToken);
        }

        return result;
    }
}