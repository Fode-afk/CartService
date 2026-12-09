using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using CartService.Domain.Snapshots;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Linq.Expressions;

namespace CartService.Infrastructure.Jobs;

internal sealed class CleanupDeletedSnapshotsJob(
    IAppDbContext context,
    ILogger<CleanupDeletedSnapshotsJob> logger,
    TimeProvider timeProvider,
    DeletedSnapshotsCleanupOptions options) : ICleanupDeletedSnapshotsJob
{
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 30)]
    [AutomaticRetry(Attempts = 0)]
    public async Task Execute(CancellationToken cancellationToken = default)
    {
        var cutoff = timeProvider.GetUtcNow() - options.RetentionPeriod;

        var results = new List<(string Table, long Count)>();

        async Task Run(string table, Func<Task<long>> purge)
        {
            try
            {
                var count = await purge();

                results.Add((table, count));

                if (count > 0)
                {
                    logger.LogInformation(
                        "Cleanup of {Table} completed. Deleted {Count} tombstones older than {Cutoff:u}",
                        table,
                        count,
                        cutoff);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(
                    ex,
                    "Cleanup of {Table} failed",
                    table);
            }
        }

        await Run(
            nameof(ProductSnapshot),
            () => PurgeAsync(
                context.ProductSnapshots,
                x => x.IsDeleted && x.UpdatedAt <= cutoff,
                nameof(ProductSnapshot.ProductId),
                cancellationToken));

        await Run(
           nameof(ProductVariantInventorySnapshot),
           () => PurgeAsync(
               context.ProductVariantInventorySnapshots,
               x => x.IsDeleted && x.UpdatedAt <= cutoff,
               nameof(ProductVariantInventorySnapshot.ProductVariantId),
               cancellationToken));

        await Run(
            nameof(ProductVariantSnapshot),
            () => PurgeAsync(
                context.ProductVariantSnapshots,
                x => x.DeletedAt <= cutoff,
                nameof(ProductVariantSnapshot.ProductVariantId),
                cancellationToken));

        var total = results.Sum(x => x.Count);

        if (total > 0)
        {
            logger.LogInformation(
                "Snapshots cleanup completed. Total deleted: {Total}. Tables processed: {Tables}",
                total,
                results.Count);
        }
    }

    private async Task<long> PurgeAsync<T>(
        IQueryable<T> source,
        Expression<Func<T, bool>> isExpired,
        string keyName,
        CancellationToken cancellationToken) where T : class
    {
        long total = 0;
        long deletedInBatch;

        do
        {
            cancellationToken.ThrowIfCancellationRequested();

            var ids = await source
                .IgnoreQueryFilters()
                .Where(isExpired)
                .OrderBy(x => EF.Property<Guid>(x, keyName))
                .Select(x => EF.Property<Guid>(x, keyName))
                .Take(options.BatchSize)
                .ToListAsync(cancellationToken);

            if (ids.Count == 0)
                break;

            deletedInBatch = await source
                .IgnoreQueryFilters()
                .Where(isExpired)
                .Where(x => ids.Contains(EF.Property<Guid>(x, keyName)))
                .ExecuteDeleteAsync(cancellationToken);

            total += deletedInBatch;

            if (deletedInBatch > 0)
                await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
        }
        while (deletedInBatch == options.BatchSize);

        return total;
    }
}