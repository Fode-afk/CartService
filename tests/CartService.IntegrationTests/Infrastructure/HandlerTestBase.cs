using CartService.Domain.Models;
using CartService.Tests.Common;
using CartService.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace CartService.IntegrationTests.Infrastructure;

public abstract class HandlerTestBase(SqlServerFixture db) : IAsyncLifetime
{
    protected static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 5, 0, TimeSpan.Zero);

    protected readonly FakeTimeProvider Time = new(Now);
    protected SqlServerFixture Db { get; } = db;

    public async ValueTask InitializeAsync()
    {
        await Db.ResetAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    protected async Task SeedCartAsync(Cart cart)
    {
        await using var context = Db.CreateContext();
        context.Carts.Add(cart);
        await context.SaveChangesAsync();
    }

    protected async Task SeedInventoryAsync(Guid variantId, int available)
    {
        await using var context = Db.CreateContext();
        context.ProductVariantInventorySnapshots.Add(new ProductVariantInventorySnapshotBuilder()
            .WithVariantId(variantId)
            .WithQuantity(available)
            .Build());
        await context.SaveChangesAsync();
    }

    protected async Task<Cart?> ReadCartAsync(Guid buyerId)
    {
        await using var context = Db.CreateContext();
        return await context.Carts.Include(c => c.Items).SingleOrDefaultAsync(c => c.BuyerId == buyerId);
    }

    protected async Task<int> CountCartsAsync()
    {
        await using var context = Db.CreateContext();
        return await context.Carts.CountAsync();
    }

    protected async Task<int> CountCartItemsAsync()
    {
        await using var context = Db.CreateContext();
        return await context.CartItems.CountAsync();
    }
}