namespace CartService.Infrastructure.Jobs;

public sealed class AnonymousCartsCleanupOptions
{
    public const string SectionName = "AnonymousCartsCleanup";

    public string CronExpression { get; init; } = "0 3 * * *";
    public TimeSpan RetentionPeriod { get; init; } = TimeSpan.FromDays(30);
    public int BatchSize { get; init; } = 500;
}