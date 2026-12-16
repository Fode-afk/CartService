using migApp.Shared.Domain.ValueObjects;

namespace CartService.Tests.Common;

public static class AvailableQuantities
{
    public static readonly IReadOnlyDictionary<Guid, Quantity> Empty =
        new Dictionary<Guid, Quantity>();

    public static IReadOnlyDictionary<Guid, Quantity> Of(
        params (Guid VariantId, int Quantity)[] entries) =>
        entries.ToDictionary(e => e.VariantId, e => Qty.Of(e.Quantity));
}