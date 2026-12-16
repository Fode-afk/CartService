using migApp.Shared.Domain.ValueObjects;

namespace CartService.Tests.Common;

public static class ProductMarketMap
{
    public static readonly IReadOnlyDictionary<Guid, IReadOnlyCollection<Market>> Empty =
        new Dictionary<Guid, IReadOnlyCollection<Market>>();

    public static IReadOnlyDictionary<Guid, IReadOnlyCollection<Market>> Of(
        params (Guid ProductId, Market[] Markets)[] entries) =>
        entries.ToDictionary(e => e.ProductId, e => (IReadOnlyCollection<Market>)e.Markets);
}