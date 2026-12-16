namespace CartService.Infrastructure.Jobs;

public sealed class DeletedSnapshotsCleanupOptions
{
    public const string SectionName = "DeletedSnapshotsCleanup";

    public string CronExpression { get; init; } = "0 */6 * * *";
    public TimeSpan RetentionPeriod { get; init; } = TimeSpan.FromDays(30);
    public int BatchSize { get; init; } = 500;
    public TimeSpan BatchDelay { get; init; } = TimeSpan.FromMilliseconds(200);
}