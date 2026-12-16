using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;

namespace CartService.Tests.Infrastructure.Interceptors;

public sealed class ThrowOnNthDeleteInterceptor(int n) : DbCommandInterceptor
{
    private int _count;

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)
            && ++_count == n)
            throw new InvalidOperationException($"Simulated delete failure on call {n}");

        return ValueTask.FromResult(result);
    }
}