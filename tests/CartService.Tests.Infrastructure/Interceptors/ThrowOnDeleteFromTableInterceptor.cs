using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;

namespace CartService.Tests.Infrastructure.Interceptors;

public sealed class ThrowOnDeleteFromTableInterceptor(string tableFragment) : DbCommandInterceptor
{
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)
            && command.CommandText.Contains(tableFragment, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Simulated delete failure for {tableFragment}");

        return ValueTask.FromResult(result);
    }
}