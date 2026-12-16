using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Jobs;
using CartService.Domain.Snapshots;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Linq.Expressions;

namespace CartService.Infrastructure.Jobs;

internal sealed class CleanupDeletedSnapshotsJob(
    IAppDbContext context,
    ILogger<CleanupDeletedSnapshotsJob> logger,
    IOptions<DeletedSnapshotsCleanupOptions> options,
    TimeProvider timeProvider) : ICleanupDeletedSnapshotsJob
{
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 30)]
    [AutomaticRetry(Attempts = 0)]
    public async Task Execute(CancellationToken cancellationToken = default)
    {
        var cutoff = timeProvider.GetUtcNow() - options.Value.RetentionPeriod;

        long totalDeleted = 0;
        var tablesProcessed = 0;
        var failures = new List<Exception>();

        async Task Run(string table, Func<Progress, Task> purge)
        {
            var progress = new Progress();

            try
            {
                await purge(progress);

                tablesProcessed++;

                if (progress.Deleted > 0)
                    logger.LogInformation(
                        "Cleanup of {Table} completed. Deleted {Count} tombstones older than {Cutoff:u}",
                        table, progress.Deleted, cutoff);
            }
            catch (OperationCanceledException)
            {
                if (progress.Deleted > 0)
                    logger.LogWarning(
                        "Cleanup of {Table} cancelled after deleting {Count} tombstones", table, progress.Deleted);

                throw;
            }
            catch (Exception ex)
            {
                failures.Add(ex);
                logger.LogError(
                    ex, "Cleanup of {Table} failed after deleting {Count} tombstones", table, progress.Deleted);
            }
            finally
            {
                totalDeleted += progress.Deleted;
            }
        }

        await Run(nameof(ProductSnapshot), p => PurgeAsync(
            context.ProductSnapshots, x => x.IsDeleted && x.UpdatedAt <= cutoff,
            nameof(ProductSnapshot.ProductId), p, cancellationToken));

        await Run(nameof(ProductVariantInventorySnapshot), p => PurgeAsync(
            context.ProductVariantInventorySnapshots, x => x.IsDeleted && x.UpdatedAt <= cutoff,
            nameof(ProductVariantInventorySnapshot.ProductVariantId), p, cancellationToken));

        await Run(nameof(ProductVariantSnapshot), p => PurgeAsync(
            context.ProductVariantSnapshots, x => x.DeletedAt <= cutoff,
            nameof(ProductVariantSnapshot.ProductVariantId), p, cancellationToken));

        if (totalDeleted > 0)
            logger.LogInformation(
                "Snapshots cleanup completed. Total deleted: {Total}. Tables processed: {Tables}",
                totalDeleted, tablesProcessed);

        if (failures.Count > 0)
            throw new AggregateException(
                $"Snapshots cleanup failed for {failures.Count} table(s)", failures);
    }

    private sealed class Progress
    {
        public long Deleted;
    }

    private async Task PurgeAsync<T>(
        IQueryable<T> source,
        Expression<Func<T, bool>> isExpired,
        string keyName,
        Progress progress,
        CancellationToken cancellationToken) where T : class
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var ids = await source
                .IgnoreQueryFilters()
                .Where(isExpired)
                .OrderBy(x => EF.Property<Guid>(x, keyName))
                .Select(x => EF.Property<Guid>(x, keyName))
                .Take(options.Value.BatchSize)
                .ToListAsync(cancellationToken);

            if (ids.Count == 0)
                break;

            progress.Deleted += await source
                .IgnoreQueryFilters()
                .Where(isExpired)
                .Where(x => ids.Contains(EF.Property<Guid>(x, keyName)))
                .ExecuteDeleteAsync(cancellationToken);

            if (ids.Count < options.Value.BatchSize)
                break;

            if (options.Value.BatchDelay > TimeSpan.Zero)
                await Task.Delay(options.Value.BatchDelay, cancellationToken);
        }
    }
}