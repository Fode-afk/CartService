using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;

namespace CartService.Tests.Infrastructure.Interceptors;

public sealed class DeleteCommandInterceptor(Func<Task>? beforeFirst = null, Action? afterEach = null)
    : DbCommandInterceptor
{
    private bool _beforeDone;

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (!_beforeDone && beforeFirst is not null && IsDelete(command))
        {
            _beforeDone = true;
            await beforeFirst();
        }

        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        if (IsDelete(command))
            afterEach?.Invoke();

        return ValueTask.FromResult(result);
    }

    private static bool IsDelete(DbCommand command) =>
        command.CommandText.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase);
}