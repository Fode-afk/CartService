using CartService.Domain.Enums;
using CartService.Domain.Errors;
using migApp.Shared.Domain.Primitives;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;

namespace CartService.Domain.Models;

public sealed class CartItem : Entity
{
    private CartItem() : base(Guid.Empty) { }
    private CartItem(
        Guid id,
        Guid variantId,
        Guid productId,
        Guid vendorId,
        Quantity quantity,
        DateTimeOffset now) : base(id)
    {
        VariantId = variantId;
        ProductId = productId;
        VendorId = vendorId;
        Quantity = quantity;
        AddedAt = now;
    }

    public Guid VariantId { get; }
    public Guid ProductId { get; }
    public Guid VendorId { get; }

    public Quantity Quantity { get; private set; }

    private readonly List<SuspensionReason> _suspensionReasons = [];
    public IReadOnlyCollection<SuspensionReason> SuspensionReasons => _suspensionReasons;
    public bool IsAvailable => _suspensionReasons.Count == 0;

    public DateTimeOffset AddedAt { get; }
    public DateTimeOffset? UpdatedAt { get; private set; }

    internal static Result<CartItem> Create(
        Guid variantId,
        Guid productId,
        Guid vendorId,
        Quantity quantity,
        Quantity availableQuantity,
        DateTimeOffset now)
    {
        if (quantity.Value == 0)
            return CartItemErrors.InvalidQuantity();

        if (quantity > availableQuantity)
            return CartItemErrors.MaxQuantityReached(availableQuantity);

        return new CartItem(
            Guid.NewGuid(),
            variantId,
            productId,
            vendorId,
            quantity,
            now);
    }

    internal Result Increase(
        Quantity delta,
        Quantity availableQuantity,
        DateTimeOffset now)
    {
        if (!IsAvailable)
            return CartItemErrors.Unavailable();

        if (delta.Value == 0)
            return CartItemErrors.InvalidQuantity();

        if ((Quantity + delta) > availableQuantity)
            return CartItemErrors.MaxQuantityReached(availableQuantity);

        Quantity = Quantity + delta;
        UpdatedAt = now;

        return Result.Ok();
    }

    internal Result SetQuantity(
        Quantity quantity,
        Quantity availableQuantity,
        DateTimeOffset now)
    {
        if (Quantity == quantity)
            return Result.Ok();

        if (!IsAvailable)
            return CartItemErrors.Unavailable();

        if (quantity.Value == 0)
            return CartItemErrors.InvalidQuantity();

        if (quantity > availableQuantity)
            return CartItemErrors.MaxQuantityReached(availableQuantity);

        Quantity = quantity;
        UpdatedAt = now;

        return Result.Ok();
    }

    internal bool Suspend(SuspensionReason reason, DateTimeOffset now)
    {
        if (_suspensionReasons.Contains(reason))
            return false;

        _suspensionReasons.Add(reason);
        UpdatedAt = now;

        return true;
    }

    internal bool TryRestore(SuspensionReason reason, DateTimeOffset now)
    {
        if (!_suspensionReasons.Remove(reason))
            return false;

        UpdatedAt = now;
        return true;
    }
}