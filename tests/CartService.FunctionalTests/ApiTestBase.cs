using CartService.Api.Grpc.V1.Protos;
using CartService.Domain.Models;
using CartService.Tests.Common;
using CartService.Tests.Infrastructure;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using migApp.Shared.Domain.ValueObjects;
using CartGrpc = CartService.Api.Grpc.V1.Protos.CartService;

namespace CartService.FunctionalTests;

public abstract class ApiTestBase(ApiFixture api) : IAsyncLifetime
{
    protected sealed record Catalog(Guid ProductId, Guid VariantId, Guid VendorId);

    protected CartGrpc.CartServiceClient Client => api.Client;
    protected SqlServerFixture Db => api.Db;
    protected FakeTimeProvider Time => api.Time;

    public async ValueTask InitializeAsync()
    {
        await Db.ResetAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    protected static AddCartItemRequest Add(Guid buyer, Guid variant, int quantity = 1, string market = "DE") =>
        new() { BuyerId = buyer.ToString(), VariantId = variant.ToString(), Quantity = quantity, Market = market };

    protected static GetCartRequest Get(Guid buyer) => new() { BuyerId = buyer.ToString() };

    protected async Task<Catalog> SeedCatalogAsync(
        Market[]? markets = null, int available = 10, bool visible = true, bool withVariant = true)
    {
        var catalog = new Catalog(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var context = Db.CreateContext();

        context.ProductSnapshots.Add(new ProductSnapshotBuilder()
            .WithProductId(catalog.ProductId).WithVendorId(catalog.VendorId)
            .Visible(visible).WithMarkets(markets ?? [Market.DE]).Build());
        context.ProductVariantInventorySnapshots.Add(new ProductVariantInventorySnapshotBuilder()
            .WithVariantId(catalog.VariantId).WithQuantity(available).Build());

        if (withVariant)
            context.ProductVariantSnapshots.Add(new ProductVariantSnapshotBuilder()
                .WithVariantId(catalog.VariantId).WithProductId(catalog.ProductId).Build());

        await context.SaveChangesAsync();
        return catalog;
    }

    protected async Task SeedCartAsync(Cart cart)
    {
        await using var context = Db.CreateContext();
        context.Carts.Add(cart);
        await context.SaveChangesAsync();
    }

    protected static ChangeCartItemQuantityRequest Change(Guid buyer, Guid variant, int quantity) =>
        new() { BuyerId = buyer.ToString(), VariantId = variant.ToString(), Quantity = quantity };

    protected async Task SetStockAsync(Guid variantId, int quantity)
    {
        await using var context = Db.CreateContext();
        var snapshot = await context.ProductVariantInventorySnapshots
            .SingleAsync(s => s.ProductVariantId == variantId);
        snapshot.TryApply(Qty.Of(quantity), Time.GetUtcNow(), snapshot.Version + 1);
        await context.SaveChangesAsync();
    }

    protected static RemoveCartItemRequest Remove(Guid buyer, Guid variant) =>
        new() { BuyerId = buyer.ToString(), VariantId = variant.ToString() };

    protected static RemoveUnavailableCartItemsRequest RemoveUnavailable(Guid buyer) =>
        new() { BuyerId = buyer.ToString() };

    protected async Task<Cart?> ReadCartFromDbAsync(Guid buyerId)
    {
        await using var context = Db.CreateContext();
        return await context.Carts.Include(c => c.Items).AsNoTracking()
            .SingleOrDefaultAsync(c => c.BuyerId == buyerId);
    }

    protected static async Task<RpcException> FailureOf<T>(AsyncUnaryCall<T> call)
    {
        try { await call; }
        catch (RpcException e) { return e; }

        throw new InvalidOperationException("The RPC was expected to fail, but completed successfully.");
    }
}