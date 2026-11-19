namespace CartService.Domain.Models;

public readonly record struct MarketSyncOutcome(int Suspended, int Restored)
{
    public bool HasChanges => Suspended > 0 || Restored > 0;
}