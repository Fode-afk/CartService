using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CartService.Tests.Infrastructure.Interceptors;

public sealed class RunOnceBeforeSaveInterceptor(Func<Task> action) : SaveChangesInterceptor
{
    private bool _done;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        if (!_done)
        {
            _done = true;
            await action();
        }

        return result;
    }
}