using CartService.Domain.Enums;
using CartService.Domain.Models;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Tests.Common;

public sealed class CartBuilder
{
    private sealed record ItemSpec(
        Guid ProductId,
        Guid VariantId,
        Guid VendorId,
        int Quantity,
        IReadOnlyList<SuspensionReason> Reasons);

    private Guid _buyerId = Guid.NewGuid();
    private Market _market = Market.DE;
    private bool _isAnonymous;
    private DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private bool _clearDomainEvents;
    private readonly List<ItemSpec> _items = [];

    public CartBuilder WithBuyerId(Guid buyerId) { _buyerId = buyerId; return this; }
    public CartBuilder WithMarket(Market market) { _market = market; return this; }
    public CartBuilder Anonymous() { _isAnonymous = true; return this; }
    public CartBuilder CreatedAt(DateTimeOffset now) { _now = now; return this; }
    public CartBuilder WithoutDomainEvents() { _clearDomainEvents = true; return this; }

    public CartBuilder WithItem(
        Guid productId,
        int quantity = 1,
        Guid? variantId = null,
        Guid? vendorId = null)
    {
        _items.Add(new ItemSpec(
            productId, 
            variantId ?? Guid.NewGuid(), 
            vendorId ?? Guid.NewGuid(), 
            quantity,
            []));
        return this;
    }

    public CartBuilder WithSuspendedItem(
        Guid productId,
        SuspensionReason reason, 
        int quantity = 1, 
        Guid? variantId = null) =>
        WithSuspendedItem(productId, [reason], quantity, variantId);

    public CartBuilder WithSuspendedItem(
        Guid productId, 
        IReadOnlyList<SuspensionReason> reasons, 
        int quantity = 1, 
        Guid? variantId = null)
    {
        _items.Add(new ItemSpec(
            productId, 
            variantId ?? Guid.NewGuid(), 
            Guid.NewGuid(),
            quantity,
            reasons));
        return this;
    }

    public CartBuilder WithItems(int count)
    {
        for (var i = 0; i < count; i++)
            WithItem(Guid.NewGuid());

        return this;
    }

    public Cart Build()
    {
        var cart = Cart.Create(_buyerId, _market, _isAnonymous, _now);

        foreach (var spec in _items)
        {
            var result = cart.AddItem(
                spec.VariantId,
                spec.ProductId,
                [_market],
                spec.VendorId,
                Qty.Of(spec.Quantity),
                Qty.Of(100),
                _now);

            if (result.IsFailure)
                throw new InvalidOperationException(
                    $"Test setup failed: Cart.AddItem returned error {result.Error}");

            foreach (var reason in spec.Reasons)
                cart.Items.Single(i => i.VariantId == spec.VariantId).Suspend(reason, _now);
        }

        if (_clearDomainEvents)
            cart.ClearDomainEvents();

        return cart;
    }
}