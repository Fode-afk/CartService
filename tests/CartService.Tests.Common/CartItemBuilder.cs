using CartService.Domain.Enums;
using CartService.Domain.Models;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;

namespace CartService.Tests.Common;

public sealed class CartItemBuilder
{
    private Guid _variantId = Guid.NewGuid();
    private Guid _productId = Guid.NewGuid();
    private Guid _vendorId = Guid.NewGuid();
    private Quantity _quantity = Qty.Of(1);
    private Quantity _availableQuantity = Qty.Of(100);
    private DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private readonly List<SuspensionReason> _suspensionReasons = [];

    public CartItemBuilder WithVariantId(Guid id) { _variantId = id; return this; }
    public CartItemBuilder WithProductId(Guid id) { _productId = id; return this; }
    public CartItemBuilder WithVendorId(Guid id) { _vendorId = id; return this; }
    public CartItemBuilder WithQuantity(int value) { _quantity = Qty.Of(value); return this; }
    public CartItemBuilder WithAvailableQuantity(int value) { _availableQuantity = Qty.Of(value); return this; }
    public CartItemBuilder AddedAt(DateTimeOffset now) { _now = now; return this; }
    public CartItemBuilder Suspended(SuspensionReason reason) { _suspensionReasons.Add(reason); return this; }

    public Result<CartItem> BuildResult() =>
        CartItem.Create(_variantId, _productId, _vendorId, _quantity, _availableQuantity, _now);

    public CartItem Build()
    {
        var result = BuildResult();

        var item = result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"Test setup failed: CartItem.Create returned error {result.Error}");

        foreach (var reason in _suspensionReasons)
            item.Suspend(reason, _now);

        return item;
    }
}