using CartService.Api.Grpc.V1.Protos;
using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.Domain.Models;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.FunctionalTests.Endpoints;

[Collection(ApiCollection.Name)]
public class ClearCartApiTests(ApiFixture api) : ApiTestBase(api)
{
    private static ClearCartRequest Clear(Guid buyer) => new() { BuyerId = buyer.ToString() };

    private async Task<(Guid Buyer, Catalog[] Catalogs)> CartWithItemsAsync(int count = 3)
    {
        var buyer = Guid.NewGuid();
        var catalogs = new List<Catalog>();

        for (var i = 0; i < count; i++)
        {
            var catalog = await SeedCatalogAsync();
            catalogs.Add(catalog);
            await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, i + 1));
        }

        return (buyer, [.. catalogs]);
    }

    [Fact]
    public async Task ClearCart_WhenCartHasItems_ShouldReturnEmptyCart()
    {
        // Arrange
        var (buyer, _) = await CartWithItemsAsync(3);

        // Act
        var response = await Client.ClearCartAsync(Clear(buyer));

        // Assert
        using var _ = new AssertionScope();
        response.BuyerId.Should().Be(buyer.ToString());
        response.IsEmpty.Should().BeTrue();
        response.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task ClearCart_ShouldDeleteItemRowsFromDatabaseAndKeepCartAndBumpVersionOnce()
    {
        // Arrange
        var (buyer, _) = await CartWithItemsAsync(3);
        var before = await ReadCartFromDbAsync(buyer);

        // Act
        await Client.ClearCartAsync(Clear(buyer));

        // Assert
        var stored = await ReadCartFromDbAsync(buyer);
        await using var context = Db.CreateContext();
        using var _ = new AssertionScope();
        stored.Should().NotBeNull();
        stored!.Id.Should().Be(before!.Id);
        stored.Items.Should().BeEmpty();
        stored.Version.Should().Be(before.Version + 1);
        stored.UpdatedAt.Should().Be(Time.GetUtcNow());
        (await context.CartItems.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ClearCart_ShouldKeepCartIdentityMarketAndAnonymityFlag()
    {
        // Arrange
        var (buyer, _) = await CartWithItemsAsync(2);
        var before = await Client.GetCartAsync(Get(buyer));

        // Act
        var response = await Client.ClearCartAsync(Clear(buyer));

        // Assert
        using var _ = new AssertionScope();
        response.CartId.Should().Be(before.CartId);
        response.Market.Should().Be(before.Market);
        response.IsAnonymous.Should().Be(before.IsAnonymous);
    }

    [Fact]
    public async Task ClearCart_ShouldReturnSameStateAsFollowingGetCart()
    {
        // Arrange
        var (buyer, _) = await CartWithItemsAsync(2);
        var warmed = await Client.GetCartAsync(Get(buyer));
        warmed.Items.Should().HaveCount(2);

        // Act
        var returned = await Client.ClearCartAsync(Clear(buyer));

        // Assert
        (await Client.GetCartAsync(Get(buyer))).Should().BeEquivalentTo(returned);
        returned.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task ClearCart_WhenCartIsFull_ShouldRemoveAllItems()
    {
        // Arrange
        var buyer = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyer).WithMarket(Market.DE)
            .WithItems(Cart.MaxDistinctItems).Build());

        // Act
        var response = await Client.ClearCartAsync(Clear(buyer));

        // Assert
        response.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task ClearCart_ShouldRemoveSuspendedItemsToo()
    {
        // Arrange
        var buyer = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyer).WithMarket(Market.DE)
            .WithItem(Guid.NewGuid())
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable)
            .WithSuspendedItem(Guid.NewGuid(), [SuspensionReason.OutOfStock, SuspensionReason.Unpublished])
            .Build());

        // Act
        var response = await Client.ClearCartAsync(Clear(buyer));

        // Assert
        using var _ = new AssertionScope();
        response.Items.Should().BeEmpty();
        (await ReadCartFromDbAsync(buyer))!.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task ClearCart_WhenCartIsAlreadyEmpty_ShouldSucceedAndNotChangeCart()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(1);
        await Client.RemoveCartItemAsync(new RemoveCartItemRequest
        { BuyerId = buyer.ToString(), VariantId = catalogs[0].VariantId.ToString() });
        var before = await ReadCartFromDbAsync(buyer);

        // Act
        var response = await Client.ClearCartAsync(Clear(buyer));

        // Assert
        var stored = await ReadCartFromDbAsync(buyer);
        using var _ = new AssertionScope();
        response.IsEmpty.Should().BeTrue();
        stored!.Version.Should().Be(before!.Version);
        stored.UpdatedAt.Should().Be(before.UpdatedAt);
    }

    [Fact]
    public async Task ClearCart_WhenRepeated_ShouldReturnSameResponseAndApplyOnlyFirstCall()
    {
        // Arrange
        var (buyer, _) = await CartWithItemsAsync(2);

        // Act
        var first = await Client.ClearCartAsync(Clear(buyer));
        var versionAfterFirst = (await ReadCartFromDbAsync(buyer))!.Version;
        Time.Advance(TimeSpan.FromMinutes(1));
        var second = await Client.ClearCartAsync(Clear(buyer));

        // Assert
        var stored = await ReadCartFromDbAsync(buyer);
        using var _ = new AssertionScope();
        second.Should().BeEquivalentTo(first);
        stored!.Version.Should().Be(versionAfterFirst);
        stored.UpdatedAt.Should().NotBe(Time.GetUtcNow());
    }

    [Fact]
    public async Task ClearCart_ThenAddCartItem_ShouldAllowFillingCartAgain()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(2);
        await Client.ClearCartAsync(Clear(buyer));

        // Act
        var response = await Client.AddCartItemAsync(Add(buyer, catalogs[0].VariantId, 4));

        // Assert
        using var _ = new AssertionScope();
        response.Items.Should().ContainSingle().Which.Quantity.Should().Be(4);
        response.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public async Task ClearCart_ShouldNotAffectCartsOfOtherBuyers()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        var other = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2));
        await Client.AddCartItemAsync(Add(other, catalog.VariantId, 3));

        await Client.ClearCartAsync(Clear(buyer));

        // Act
        var otherCart = await Client.GetCartAsync(Get(other));

        // Assert
        using var _ = new AssertionScope();
        otherCart.Items.Should().ContainSingle().Which.Quantity.Should().Be(3);
        otherCart.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public async Task ClearCart_WhenBuyerHasNoCart_ShouldFailWithNotFoundAndCreateNoCart()
    {
        // Arrange
        var buyer = Guid.NewGuid();

        // Act
        var failure = await FailureOf(Client.ClearCartAsync(Clear(buyer)));

        // Assert
        using var _ = new AssertionScope();
        failure.ShouldBe(StatusCode.NotFound, CartErrors.NotFound());
        (await ReadCartFromDbAsync(buyer)).Should().BeNull();
    }

    [Fact]
    public async Task ClearCart_WhenOnlyOtherBuyerHasCart_ShouldFailWithNotFoundAndNotTouchOtherCart()
    {
        // Arrange
        var (other, _) = await CartWithItemsAsync(2);

        // Act
        var failure = await FailureOf(Client.ClearCartAsync(Clear(Guid.NewGuid())));

        // Assert
        using var _ = new AssertionScope();
        failure.StatusCode.Should().Be(StatusCode.NotFound);
        (await Client.GetCartAsync(Get(other))).Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task ClearCart_WhenBuyerIdIsEmptyGuid_ShouldFailWithInvalidArgumentAndKeepCarts()
    {
        // Arrange
        var (buyer, _) = await CartWithItemsAsync(1);

        // Act
        var failure = await FailureOf(Client.ClearCartAsync(Clear(Guid.Empty)));

        // Assert
        using var _ = new AssertionScope();
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
        failure.Trailers.Get("validation-errors-bin").Should().NotBeNull();
        (await Client.GetCartAsync(Get(buyer))).Items.Should().ContainSingle();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("123")]
    public async Task ClearCart_WhenBuyerIdIsMalformed_ShouldFailWithInvalidArgument(string buyerId)
    {
        // Act
        var failure = await FailureOf(Client.ClearCartAsync(new ClearCartRequest { BuyerId = buyerId }));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task ClearCart_WhenCalledInParallelWithAddCartItem_ShouldNeverLoseAnUpdateSilently()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(available: 100);
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 1));

        // Act
        var calls = new List<Task<RpcException?>>
        {
            Attempt(() => Client.ClearCartAsync(Clear(buyer)).ResponseAsync)
        };
        calls.AddRange(Enumerable.Range(0, 5)
            .Select(_ => Attempt(() => Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 1)).ResponseAsync)));
        var results = await Task.WhenAll(calls);

        // Assert
        results.Where(r => r is not null).Should().OnlyContain(e => e!.StatusCode == StatusCode.Aborted);

        var stored = await ReadCartFromDbAsync(buyer);
        stored.Should().NotBeNull();
        stored!.Items.Count.Should().BeLessThanOrEqualTo(1);

        static async Task<RpcException?> Attempt<T>(Func<Task<T>> call)
        {
            try { await call(); return null; }
            catch (RpcException e) { return e; }
        }
    }

    [Fact]
    public async Task ClearCart_ShouldReturnFullCartContractFields()
    {
        // Arrange
        var (buyer, _) = await CartWithItemsAsync(2);

        // Act
        var response = await Client.ClearCartAsync(Clear(buyer));

        // Assert
        using var _ = new AssertionScope();
        response.CartId.Should().NotBeNullOrEmpty();
        response.BuyerId.Should().Be(buyer.ToString());
        response.Market.Should().Be("DE");
        response.IsAnonymous.Should().BeTrue();
        response.IsEmpty.Should().BeTrue();
        response.Items.Should().BeEmpty();
    }
}
