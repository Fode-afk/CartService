namespace CartService.Infrastructure.Jobs;

public sealed class SyncCartItemsMarketOptions
{
    public const string SectionName = "SyncCartItemsMarket";

    public int BatchSize { get; init; } = 100;
    public int MaxConcurrencyAttempts { get; init; } = 3;
}
