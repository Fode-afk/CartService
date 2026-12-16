namespace CartService.Infrastructure.Jobs;

public sealed class SuspendInventoryCartItemOptions
{
    public const string SectionName = "SuspendInventoryCartItem";

    public int BatchSize { get; init; } = 100;
    public int MaxConcurrencyAttempts { get; init; } = 3;
}