using CartService.Api.Grpc.V1.Protos;
using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.FunctionalTests.Endpoints;

[Collection(ApiCollection.Name)]
public class RemoveUnavailableCartItemsApiTests(ApiFixture api) : ApiTestBase(api)
{
    private sealed record Seeded(Guid Buyer, Guid AvailableVariant, Guid SuspendedVariant);

    private async Task<Seeded> CartWithOneSuspendedAsync(
        params SuspensionReason[] reasons)
    {
        var buyer = Guid.NewGuid();
        var available = await SeedCatalogAsync();
        var suspended = await SeedCatalogAsync();

        await SeedCartAsync(new CartBuilder().WithBuyerId(buyer).WithMarket(Market.DE)
            .WithItem(available.ProductId, 2, available.VariantId)
            .WithSuspendedItem(suspended.ProductId, reasons.Length == 0 ? [SuspensionReason.MarketUnavailable] : reasons,
                3, suspended.VariantId)
            .Build());

        return new Seeded(buyer, available.VariantId, suspended.VariantId);
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_ShouldRemoveOnlySuspendedAndKeepAvailableUntouched()
    {
        // Arrange
        var seeded = await CartWithOneSuspendedAsync();

        // Act
        var response = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(seeded.Buyer));

        // Assert
        using var _ = new AssertionScope();
        response.BuyerId.Should().Be(seeded.Buyer.ToString());
        var item = response.Items.Should().ContainSingle().Subject;
        item.VariantId.Should().Be(seeded.AvailableVariant.ToString());
        item.Quantity.Should().Be(2);
        item.IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_ShouldDeleteRowsFromDatabaseAndBumpVersionOnce()
    {
        // Arrange
        var seeded = await CartWithOneSuspendedAsync();
        var before = await ReadCartFromDbAsync(seeded.Buyer);

        // Act
        await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(seeded.Buyer));
        
        // Assert
        var stored = await ReadCartFromDbAsync(seeded.Buyer);
        await using var context = Db.CreateContext();
        using var _ = new AssertionScope();
        stored!.Items.Should().ContainSingle();
        stored.Version.Should().Be(before!.Version + 1);
        stored.UpdatedAt.Should().Be(Time.GetUtcNow());
        (await context.CartItems.CountAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData(SuspensionReason.MarketUnavailable)]
    [InlineData(SuspensionReason.OutOfStock)]
    [InlineData(SuspensionReason.Unpublished)]
    public async Task RemoveUnavailableCartItems_ShouldRemoveItemSuspendedForAnyReason(SuspensionReason reason)
    {
        // Arrange
        var seeded = await CartWithOneSuspendedAsync(reason);

        // Act
        var response = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(seeded.Buyer));
        
        // Assert
        response.Items.Should().ContainSingle().Which.VariantId.Should().Be(seeded.AvailableVariant.ToString());
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_WhenItemHasSeveralReasons_ShouldRemoveIt()
    {
        // Arrange
        var seeded = await CartWithOneSuspendedAsync(SuspensionReason.OutOfStock, SuspensionReason.Unpublished);

        // Act
        var response = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(seeded.Buyer));

        // Assert
        response.Items.Should().NotContain(i => i.VariantId == seeded.SuspendedVariant.ToString());
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_WhenAllItemsAreSuspended_ShouldReturnEmptyCartThatStillExists()
    {
        // Arrange
        var buyer = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyer).WithMarket(Market.BY)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.OutOfStock)
            .Build());
        var before = await Client.GetCartAsync(Get(buyer));

        // Act
        var response = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(buyer));

        // Assert
        using var _ = new AssertionScope();
        response.IsEmpty.Should().BeTrue();
        response.Items.Should().BeEmpty();
        response.CartId.Should().Be(before.CartId);
        response.Market.Should().Be("BY");
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_ShouldReturnSameStateAsFollowingGetCart()
    {
        // Arrange
        var seeded = await CartWithOneSuspendedAsync();
        var warmed = await Client.GetCartAsync(Get(seeded.Buyer)); 
        warmed.Items.Should().HaveCount(2);

        // Act
        var returned = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(seeded.Buyer));

        // Assert
        (await Client.GetCartAsync(Get(seeded.Buyer))).Should().BeEquivalentTo(returned);
        returned.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_WhenItemWasSuspendedAndThenRestored_ShouldKeepIt()
    {
        // Arrange
        var buyer = Guid.NewGuid();
        var catalog = await SeedCatalogAsync();
        var cart = new CartBuilder().WithBuyerId(buyer).WithMarket(Market.DE)
            .WithSuspendedItem(catalog.ProductId, SuspensionReason.MarketUnavailable, 2, catalog.VariantId)
            .Build();
        cart.Items.Single().TryRestore(SuspensionReason.MarketUnavailable, Time.GetUtcNow());
        await SeedCartAsync(cart);

        // Act
        var response = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(buyer));

        // Assert
        response.Items.Should().ContainSingle().Which.IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_ShouldRemoveItemSuspendedAfterBeingAddedThroughApi()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2));

        await using (var context = Db.CreateContext())
        {
            var cart = await context.Carts.Include(c => c.Items).SingleAsync(c => c.BuyerId == buyer);
            cart.SetItemSuspension(catalog.VariantId, SuspensionReason.OutOfStock, suspend: true, Time.GetUtcNow());
            await context.SaveChangesAsync();
        }

        // Act
        var response = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(buyer));

        // Assert
        response.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_WhenNothingIsUnavailable_ShouldSucceedAndNotChangeCart()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2));
        var before = await ReadCartFromDbAsync(buyer);

        // Act
        var response = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(buyer));

        // Assert
        var stored = await ReadCartFromDbAsync(buyer);
        using var _ = new AssertionScope();
        response.Items.Should().ContainSingle().Which.Quantity.Should().Be(2);
        stored!.Version.Should().Be(before!.Version);
        stored.UpdatedAt.Should().Be(before.UpdatedAt);
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_WhenCartIsEmpty_ShouldSucceed()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId));
        await Client.ClearCartAsync(new ClearCartRequest { BuyerId = buyer.ToString() });

        // Act
        var response = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(buyer));

        // Assert
        response.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_WhenRepeated_ShouldReturnSameResponseAndApplyOnlyFirstCall()
    {
        // Arrange
        var seeded = await CartWithOneSuspendedAsync();

        // Act
        var first = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(seeded.Buyer));
        var versionAfterFirst = (await ReadCartFromDbAsync(seeded.Buyer))!.Version;
        Time.Advance(TimeSpan.FromMinutes(1));
        var second = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(seeded.Buyer));

        // Assert
        var stored = await ReadCartFromDbAsync(seeded.Buyer);
        using var _ = new AssertionScope();
        second.Should().BeEquivalentTo(first);
        stored!.Version.Should().Be(versionAfterFirst);
        stored.UpdatedAt.Should().NotBe(Time.GetUtcNow());
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_ThenAddSameVariant_ShouldCreateFreshAvailableItem()
    {
        // Arrange
        var seeded = await CartWithOneSuspendedAsync();
        await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(seeded.Buyer));

        // Act
        var response = await Client.AddCartItemAsync(Add(seeded.Buyer, seeded.SuspendedVariant, 4));

        // Assert
        response.Items.Single(i => i.VariantId == seeded.SuspendedVariant.ToString())
            .Should().Match<CartItemResponse>(i => i.Quantity == 4 && i.IsAvailable && i.SuspensionReasons.Count == 0);
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_ShouldNotAffectSuspendedItemsInCartsOfOtherBuyers()
    {
        // Arrange
        var mine = await CartWithOneSuspendedAsync();
        var other = await CartWithOneSuspendedAsync();

        // Act
        await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(mine.Buyer));

        // Assert
        var otherCart = await Client.GetCartAsync(Get(other.Buyer));
        using var _ = new AssertionScope();
        otherCart.Items.Should().HaveCount(2);
        otherCart.Items.Should().Contain(i => !i.IsAvailable);
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_WhenBuyerHasNoCart_ShouldFailWithNotFoundAndCreateNoCart()
    {
        // Arrange
        var buyer = Guid.NewGuid();

        // Act
        var failure = await FailureOf(Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(buyer)));

        // Assert
        using var _ = new AssertionScope();
        failure.ShouldBe(StatusCode.NotFound, CartErrors.NotFound());
        (await ReadCartFromDbAsync(buyer)).Should().BeNull();
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_WhenBuyerIdIsEmptyGuid_ShouldFailWithInvalidArgumentAndKeepCarts()
    {
        // Arrange
        var seeded = await CartWithOneSuspendedAsync();

        // Act
        var failure = await FailureOf(Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(Guid.Empty)));

        // Assert
        using var _ = new AssertionScope();
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
        failure.Trailers.Get("validation-errors-bin").Should().NotBeNull();
        (await Client.GetCartAsync(Get(seeded.Buyer))).Items.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("123")]
    public async Task RemoveUnavailableCartItems_WhenBuyerIdIsMalformed_ShouldFailWithInvalidArgument(string buyerId)
    {
        // Act
        var failure = await FailureOf(
            Client.RemoveUnavailableCartItemsAsync(new RemoveUnavailableCartItemsRequest { BuyerId = buyerId }));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_WhenCalledInParallelWithChangeQuantity_ShouldNeverLoseAnUpdateSilently()
    {
        // Arrange
        var seeded = await CartWithOneSuspendedAsync();

        // Act
        var calls = new[]
        {
            Attempt(() => Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(seeded.Buyer)).ResponseAsync),
            Attempt(() => Client.ChangeCartItemQuantityAsync(Change(seeded.Buyer, seeded.AvailableVariant, 5)).ResponseAsync),
        };
        var results = await Task.WhenAll(calls);

        // Assert
        results.Where(r => r is not null).Should().OnlyContain(e => e!.StatusCode == StatusCode.Aborted);

        var stored = (await ReadCartFromDbAsync(seeded.Buyer))!;
        using var _ = new AssertionScope();
        stored.Items.Should().NotContain(i => i.VariantId == seeded.SuspendedVariant); 
        if (results[0] is null)
            stored.Items.Should().OnlyContain(i => i.IsAvailable);
        if (results[1] is null)
            stored.Items.Single(i => i.VariantId == seeded.AvailableVariant).Quantity.Value.Should().Be(5);

        static async Task<RpcException?> Attempt<T>(Func<Task<T>> call)
        {
            try { await call(); return null; }
            catch (RpcException e) { return e; }
        }
    }

    [Fact]
    public async Task RemoveUnavailableCartItems_ShouldReturnFullCartContractFields()
    {
        // Arrange
        var seeded = await CartWithOneSuspendedAsync();

        // Act
        var response = await Client.RemoveUnavailableCartItemsAsync(RemoveUnavailable(seeded.Buyer));

        // Assert
        var item = response.Items.Single();
        using var _ = new AssertionScope();
        response.CartId.Should().NotBeNullOrEmpty();
        response.BuyerId.Should().Be(seeded.Buyer.ToString());
        response.Market.Should().Be("DE");
        response.IsAnonymous.Should().BeFalse();
        response.IsEmpty.Should().BeFalse();
        item.ProductId.Should().NotBeNullOrEmpty();
        item.VendorId.Should().NotBeNullOrEmpty();
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
    }
}