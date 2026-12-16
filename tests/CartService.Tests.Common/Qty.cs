using migApp.Shared.Domain.ValueObjects;

namespace CartService.Tests.Common;

public static class Qty
{
    public static Quantity Of(int value) => Quantity.Create(value).Value;
    public static Quantity Zero => Quantity.Zero;
}