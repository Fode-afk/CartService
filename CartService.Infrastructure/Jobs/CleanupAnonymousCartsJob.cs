using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using Hangfire;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;

namespace CartService.Infrastructure.Jobs;

internal sealed class CleanupAnonymousCartsJob(
    IAppDbContext context,
    ILogger<CleanupAnonymousCartsJob> logger,
    TimeProvider timeProvider,
    AnonymousCartsCleanupOptions options) : ICleanupAnonymousCartsJob
{
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 30)]
    [AutomaticRetry(Attempts = 0)]
    public async Task Execute(CancellationToken cancellationToken = default)
    {
        var cutoff = timeProvider.GetUtcNow() - options.RetentionPeriod;
        long totalDeleted = 0;

        long deletedInBatch;
        do
        {
            cancellationToken.ThrowIfCancellationRequested();

            var ids = await context.Carts
                .Where(c => c.IsAnonymous && (c.UpdatedAt ?? c.CreatedAt) <= cutoff)
                .OrderBy(c => c.Id)
                .Select(c => c.Id)
                .Take(options.BatchSize)
                .ToListAsync(cancellationToken);

            if (ids.Count == 0)
                break;

            deletedInBatch = await context.Carts
                .Where(c => ids.Contains(c.Id))
                .ExecuteDeleteAsync(cancellationToken);

            totalDeleted += deletedInBatch;

            if (deletedInBatch > 0)
                await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
        }
        while (deletedInBatch == options.BatchSize);

        if (totalDeleted > 0)
            logger.LogInformation(
                "Cleanup anonymous carts: removed {Count} carts inactive since {Cutoff:u}",
                totalDeleted, cutoff);
    }
}