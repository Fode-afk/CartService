using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Errors;
using migApp.Shared.Domain.Primitives;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;

namespace CartService.Domain.Models;

public sealed class Cart : AggregateRoot, IVersioned
{
    private Cart() : base(Guid.Empty) { }
    private Cart(
        Guid id,
        Guid buyerId,
        Market market,
        bool isAnonymous,
        DateTimeOffset now) : base(id)
    {
        BuyerId = buyerId;
        Market = market;
        IsAnonymous = isAnonymous;
        CreatedAt = now;
    }

    public Guid BuyerId { get; }
    public Market Market { get; private set; }

    public bool IsAnonymous { get; private set; }

    public const int MaxDistinctItems = 100;
    private readonly List<CartItem> _items = [];
    public IReadOnlyCollection<CartItem> Items => _items;

    public bool IsEmpty => _items.Count == 0;

    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset? UpdatedAt { get; private set; }

    public long Version { get; private set; } = 0;

    public static Cart Create(
        Guid buyerId,
        Market market,
        bool isAnonymous,
        DateTimeOffset now)
    {
        var cart = new Cart(
            Guid.NewGuid(),
            buyerId,
            market,
            isAnonymous,
            now);

        cart.RaiseDomainEvent(new CartCreatedDomainEvent(cart.BuyerId));

        return cart;
    }

    public bool MarkAsRegistered(DateTimeOffset now)
    {
        if (!IsAnonymous)
            return false;

        IsAnonymous = false;
        UpdatedAt = now;
        Version++;

        RaiseDomainEvent(new CartRegisteredDomainEvent(BuyerId));

        return true;
    }

    public MarketSyncOutcome UpdateMarket(
        Market market,
        IReadOnlyDictionary<Guid, IReadOnlyCollection<Market>> productMarkets,
        SuspensionReason reason,
        DateTimeOffset now)
    {
        if (Market == market)
            return default;

        Market = market;

        var outcome = ApplyMarketAvailability(productMarkets, reason, now);

        UpdatedAt = now;
        Version++;

        RaiseDomainEvent(new CartMarketUpdatedDomainEvent(BuyerId));
        RaiseItemsEvents(outcome);

        return outcome;
    }

    public void Merge(
        IReadOnlyCollection<CartItem> guestItems,
        IReadOnlyDictionary<Guid, Quantity> availableQuantities,
        IReadOnlyDictionary<Guid, IReadOnlyCollection<Market>> productMarkets,
        DateTimeOffset now)
    {
        var changed = false;

        foreach (var guestItem in guestItems)
        {
            if (!availableQuantities.TryGetValue(guestItem.VariantId, out var available) ||
                !productMarkets.TryGetValue(guestItem.ProductId, out var markets))
                continue;

            if (!markets.Contains(Market))
                continue;

            var existing = _items.FirstOrDefault(i => i.VariantId == guestItem.VariantId);

            if (existing is not null)
            {
                var sum = existing.Quantity + guestItem.Quantity;
                var target = sum > available ? available : sum;

                if (target <= existing.Quantity)
                    continue;

                if (existing.SetQuantity(target, available, now).IsSuccess)
                    changed = true;

                continue;
            }

            if (_items.Count >= MaxDistinctItems)
                continue;

            var quantity = guestItem.Quantity > available ? available : guestItem.Quantity;

            var itemResult = CartItem.Create(
                guestItem.VariantId,
                guestItem.ProductId,
                guestItem.VendorId,
                quantity,
                available,
                now);

            if (itemResult.IsFailure)
                continue;

            _items.Add(itemResult.Value);
            changed = true;
        }

        if (!changed)
            return;

        UpdatedAt = now;
        Version++;

        RaiseDomainEvent(new CartMergedDomainEvent(BuyerId));
    }

    public Result AddItem(
        Guid variantId,
        Guid productId,
        IReadOnlyList<Market> availableMarkets,
        Guid vendorId,
        Quantity quantity,
        Quantity availableQuantity,
        DateTimeOffset now)
    {
        var existing = _items.FirstOrDefault(i => i.VariantId == variantId);

        if (existing is not null)
        {
            var result = existing.Increase(
               quantity,
               availableQuantity,
               now);

            if (result.IsFailure)
                return result;

            UpdatedAt = now;
            Version++;

            RaiseDomainEvent(new CartItemQuantityChangedDomainEvent(BuyerId));

            return Result.Ok();
        }

        if (!availableMarkets.Contains(Market))
            return CartErrors.NotAvailableInMarket();

        if (_items.Count >= MaxDistinctItems)
            return CartErrors.DistinctItemsLimitReached(MaxDistinctItems);

        var itemResult = CartItem.Create(
            variantId,
            productId,
            vendorId,
            quantity,
            availableQuantity,
            now);

        if (itemResult.IsFailure)
            return itemResult;

        _items.Add(itemResult.Value);

        UpdatedAt = now;
        Version++;

        RaiseDomainEvent(new CartItemAddedDomainEvent(BuyerId));

        return Result.Ok();
    }

    public Result ChangeQuantity(
        Guid variantId,
        Quantity quantity,
        Quantity availableQuantity,
        DateTimeOffset now)
    {
        if (quantity.Value == 0)
            return RemoveItem(variantId, now);

        var item = _items.FirstOrDefault(i => i.VariantId == variantId);

        if (item is null)
            return CartItemErrors.NotFound();

        if (item.Quantity == quantity)
            return Result.Ok();

        var result = item.SetQuantity(quantity, availableQuantity, now);

        if (result.IsFailure)
            return result;

        UpdatedAt = now;
        Version++;

        RaiseDomainEvent(new CartItemQuantityChangedDomainEvent(BuyerId));

        return Result.Ok();
    }

    public Result RemoveItem(Guid variantId, DateTimeOffset now)
    {
        var item = _items.FirstOrDefault(i => i.VariantId == variantId);

        if (item is null)
            return CartItemErrors.NotFound();

        _items.Remove(item);

        UpdatedAt = now;
        Version++;

        RaiseDomainEvent(new CartItemRemovedDomainEvent(BuyerId));

        return Result.Ok();
    }

    public void Clear(DateTimeOffset now)
    {
        if (IsEmpty)
            return;

        _items.Clear();

        UpdatedAt = now;
        Version++;

        RaiseDomainEvent(new CartClearedDomainEvent(BuyerId));
    }

    public void RemoveUnavailable(DateTimeOffset now)
    {
        var removed = _items.RemoveAll(i => !i.IsAvailable);

        if (removed == 0)
            return;

        UpdatedAt = now;
        Version++;

        RaiseDomainEvent(new CartItemsRemovedUnavailableDomainEvent(BuyerId));
    }

    public MarketSyncOutcome SyncMarketAvailability(
        IReadOnlyDictionary<Guid, IReadOnlyCollection<Market>> productMarkets,
        SuspensionReason reason,
        DateTimeOffset now)
    {
        var outcome = ApplyMarketAvailability(productMarkets, reason, now);

        if (!outcome.HasChanges)
            return outcome;

        UpdatedAt = now;
        Version++;

        RaiseItemsEvents(outcome);

        return outcome;
    }

    private MarketSyncOutcome ApplyMarketAvailability(
        IReadOnlyDictionary<Guid, IReadOnlyCollection<Market>> productMarkets,
        SuspensionReason reason,
        DateTimeOffset now)
    {
        var suspended = 0;
        var restored = 0;

        foreach (var item in _items)
        {
            if (!productMarkets.TryGetValue(item.ProductId, out var markets))
                continue;

            if (markets.Contains(Market))
            {
                if (item.TryRestore(reason, now))
                    restored++;
            }
            else if (item.Suspend(reason, now))
                suspended++;
        }

        return new MarketSyncOutcome(suspended, restored);
    }

    private void RaiseItemsEvents(MarketSyncOutcome outcome)
    {
        if (outcome.Suspended > 0)
            RaiseDomainEvent(new CartItemsSuspendedDomainEvent(BuyerId));

        if (outcome.Restored > 0)
            RaiseDomainEvent(new CartItemsRestoredDomainEvent(BuyerId));
    }

    public bool SetItemSuspension(
        Guid variantId,
        SuspensionReason reason,
        bool suspend,
        DateTimeOffset now)
    {
        var item = _items.FirstOrDefault(i => i.VariantId == variantId);

        if (item is null)
            return false;

        var changed = suspend
            ? item.Suspend(reason, now)
            : item.TryRestore(reason, now);

        if (!changed)
            return false;

        UpdatedAt = now;
        Version++;

        RaiseDomainEvent(suspend
            ? new CartItemSuspendedDomainEvent(BuyerId)
            : new CartItemRestoredDomainEvent(BuyerId));

        return true;
    }

    public int SetProductItemsSuspension(
        Guid productId,
        SuspensionReason reason,
        bool suspend,
        DateTimeOffset now)
    {
        var changed = 0;

        foreach (var item in _items.Where(i => i.ProductId == productId))
            if (suspend ? item.Suspend(reason, now) : item.TryRestore(reason, now))
                changed++;

        if (changed == 0)
            return 0;

        UpdatedAt = now;
        Version++;

        RaiseDomainEvent(suspend
            ? new CartItemsSuspendedDomainEvent(BuyerId)
            : new CartItemsRestoredDomainEvent(BuyerId));

        return changed;
    }

    public void MarkDeleted() => RaiseDomainEvent(new CartDeletedDomainEvent(BuyerId));
}