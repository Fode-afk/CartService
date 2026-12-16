namespace CartService.Infrastructure.Jobs;

public sealed class SuspendProductCartItemsOptions
{
    public const string SectionName = "SuspendProductCartItems";

    public int BatchSize { get; init; } = 100;
    public int MaxConcurrencyAttempts { get; init; } = 3;
}
