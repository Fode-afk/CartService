using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using Hangfire;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CartService.Infrastructure.Jobs;

internal sealed class CleanupAnonymousCartsJob(
    IAppDbContext context,
    ILogger<CleanupAnonymousCartsJob> logger,
    IOptions<AnonymousCartsCleanupOptions> options,
    TimeProvider timeProvider) : ICleanupAnonymousCartsJob
{
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 30)]
    [AutomaticRetry(Attempts = 0)]
    public async Task Execute(CancellationToken cancellationToken = default)
    {
        var cutoff = timeProvider.GetUtcNow() - options.Value.RetentionPeriod;
        long totalDeleted = 0;

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var ids = await context.Carts
                    .Where(c => c.IsAnonymous && (c.UpdatedAt ?? c.CreatedAt) <= cutoff)
                    .OrderBy(c => c.Id)
                    .Select(c => c.Id)
                    .Take(options.Value.BatchSize)
                    .ToListAsync(cancellationToken);

                if (ids.Count == 0)
                    break;

                totalDeleted += await context.Carts
                    .Where(c => ids.Contains(c.Id)
                             && c.IsAnonymous
                             && (c.UpdatedAt ?? c.CreatedAt) <= cutoff)
                    .ExecuteDeleteAsync(cancellationToken);

                if (ids.Count < options.Value.BatchSize)
                    break;

                if (options.Value.BatchDelay > TimeSpan.Zero)
                    await Task.Delay(options.Value.BatchDelay, cancellationToken);
            }
        }
        finally
        {
            if (totalDeleted > 0)
                logger.LogInformation(
                    "Cleanup anonymous carts: removed {Count} carts inactive since {Cutoff:u}",
                    totalDeleted, cutoff);
        }
    }
}