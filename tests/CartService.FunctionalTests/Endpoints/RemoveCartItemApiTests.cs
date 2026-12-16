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
public class RemoveCartItemApiTests(ApiFixture api) : ApiTestBase(api)
{
    private async Task<(Guid Buyer, Catalog[] Catalogs)> CartWithItemsAsync(int count = 2)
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
    public async Task RemoveCartItem_ShouldRemoveOnlyThatItemAndKeepOthersUntouched()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(3);
        var removed = catalogs[0];

        // Act
        var response = await Client.RemoveCartItemAsync(Remove(buyer, removed.VariantId));

        // Assert
        using var _ = new AssertionScope();
        response.BuyerId.Should().Be(buyer.ToString());
        response.IsEmpty.Should().BeFalse();
        response.Items.Select(i => i.VariantId).Should()
            .BeEquivalentTo(catalogs.Skip(1).Select(c => c.VariantId.ToString()));
        response.Items.Select(i => i.Quantity).Should().BeEquivalentTo([2, 3]);
    }

    [Fact]
    public async Task RemoveCartItem_ShouldDeleteRowFromDatabaseAndBumpVersionOnce()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(2);
        var before = await ReadCartFromDbAsync(buyer);

        // Act
        await Client.RemoveCartItemAsync(Remove(buyer, catalogs[0].VariantId));

        // Assert
        var stored = await ReadCartFromDbAsync(buyer);
        await using var context = Db.CreateContext();
        using var _ = new AssertionScope();
        stored!.Items.Should().ContainSingle();
        stored.Version.Should().Be(before!.Version + 1);
        stored.UpdatedAt.Should().Be(Time.GetUtcNow());
        (await context.CartItems.CountAsync()).Should().Be(1); 
    }

    [Fact]
    public async Task RemoveCartItem_WhenLastItemIsRemoved_ShouldReturnEmptyCartThatStillExists()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(1);
        var before = await Client.GetCartAsync(Get(buyer));

        // Act
        var response = await Client.RemoveCartItemAsync(Remove(buyer, catalogs[0].VariantId));

        // Assert
        using var _ = new AssertionScope();
        response.IsEmpty.Should().BeTrue();
        response.Items.Should().BeEmpty();
        response.CartId.Should().Be(before.CartId);
        response.Market.Should().Be(before.Market);
        (await ReadCartFromDbAsync(buyer)).Should().NotBeNull();
    }

    [Fact]
    public async Task RemoveCartItem_ShouldReturnSameStateAsFollowingGetCart()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(2);
        var warmed = await Client.GetCartAsync(Get(buyer)); 
        warmed.Items.Should().HaveCount(2);

        // Act
        var returned = await Client.RemoveCartItemAsync(Remove(buyer, catalogs[0].VariantId));

        // Assert
        (await Client.GetCartAsync(Get(buyer))).Should().BeEquivalentTo(returned);
        returned.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task RemoveCartItem_ThenAddSameVariant_ShouldCreateFreshItem()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(1);
        await Client.RemoveCartItemAsync(Remove(buyer, catalogs[0].VariantId));

        // Act
        var response = await Client.AddCartItemAsync(Add(buyer, catalogs[0].VariantId, 4));

        // Assert
        response.Items.Should().ContainSingle().Which.Quantity.Should().Be(4);
    }

    [Fact]
    public async Task RemoveCartItem_WhenCartWasFull_ShouldFreeSlotForNewItem()
    {
        // Arrange
        var buyer = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyer).WithMarket(Market.DE)
            .WithItems(Cart.MaxDistinctItems - 1)
            .WithItem(Guid.NewGuid(), 1, variantId)
            .Build());
        var extra = await SeedCatalogAsync();
        (await FailureOf(Client.AddCartItemAsync(Add(buyer, extra.VariantId)))).StatusCode
            .Should().Be(StatusCode.FailedPrecondition);

        // Act
        await Client.RemoveCartItemAsync(Remove(buyer, variantId));
        var response = await Client.AddCartItemAsync(Add(buyer, extra.VariantId));

        // Assert
        response.Items.Should().HaveCount(Cart.MaxDistinctItems);
    }

    [Fact]
    public async Task RemoveCartItem_WhenItemIsSuspended_ShouldRemoveIt()
    {
        // Arrange
        var buyer = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyer).WithMarket(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), [SuspensionReason.MarketUnavailable, SuspensionReason.OutOfStock], 2, variantId)
            .Build());

        // Act
        var response = await Client.RemoveCartItemAsync(Remove(buyer, variantId));

        // Assert
        response.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveCartItem_WhenCatalogDataNoLongerExists_ShouldStillRemoveItem()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(1);
        await using (var context = Db.CreateContext())
        {
            context.ProductSnapshots.RemoveRange(context.ProductSnapshots);
            context.ProductVariantSnapshots.RemoveRange(context.ProductVariantSnapshots);
            context.ProductVariantInventorySnapshots.RemoveRange(context.ProductVariantInventorySnapshots);
            await context.SaveChangesAsync();
        }

        // Act
        var response = await Client.RemoveCartItemAsync(Remove(buyer, catalogs[0].VariantId));

        // Assert
        response.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveCartItem_WhenRepeated_ShouldSucceedBothTimesAndApplyOnlyFirstCall()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(2);
        var request = Remove(buyer, catalogs[0].VariantId);

        // Act
        var first = await Client.RemoveCartItemAsync(request);
        var versionAfterFirst = (await ReadCartFromDbAsync(buyer))!.Version;
        Time.Advance(TimeSpan.FromMinutes(1));
        var second = await Client.RemoveCartItemAsync(request);

        // Assert
        var stored = await ReadCartFromDbAsync(buyer);
        using var _ = new AssertionScope();
        second.Should().BeEquivalentTo(first);
        stored!.Version.Should().Be(versionAfterFirst);
        stored.UpdatedAt.Should().NotBe(Time.GetUtcNow());
    }

    [Fact]
    public async Task RemoveCartItem_WhenVariantIsNotInCart_ShouldSucceedAndNotChangeCart()
    {
        // Arrange
        var (buyer, _) = await CartWithItemsAsync(2);
        var before = await ReadCartFromDbAsync(buyer);

        // Act
        var response = await Client.RemoveCartItemAsync(Remove(buyer, Guid.NewGuid()));

        // Assert
        var stored = await ReadCartFromDbAsync(buyer);
        using var _ = new AssertionScope();
        response.Items.Should().HaveCount(2);
        stored!.Version.Should().Be(before!.Version);
        stored.UpdatedAt.Should().Be(before.UpdatedAt);
    }

    [Fact]
    public async Task RemoveCartItem_WhenCartIsEmpty_ShouldSucceed()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(1);
        await Client.ClearCartAsync(new ClearCartRequest { BuyerId = buyer.ToString() });

        // Act
        var response = await Client.RemoveCartItemAsync(Remove(buyer, catalogs[0].VariantId));

        // Assert
        response.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task RemoveCartItem_ShouldNotAffectSameVariantInCartsOfOtherBuyers()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        var other = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2));
        await Client.AddCartItemAsync(Add(other, catalog.VariantId, 3));

        // Act
        await Client.RemoveCartItemAsync(Remove(buyer, catalog.VariantId));

        // Assert
        (await Client.GetCartAsync(Get(other))).Items.Should().ContainSingle().Which.Quantity.Should().Be(3);
    }

    [Fact]
    public async Task RemoveCartItem_WhenVariantExistsOnlyInAnotherBuyersCart_ShouldNotRemoveIt()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var owner = Guid.NewGuid();
        var intruder = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(owner, catalog.VariantId, 2));
        await Client.AddCartItemAsync(Add(intruder, (await SeedCatalogAsync()).VariantId, 1));

        // Act
        await Client.RemoveCartItemAsync(Remove(intruder, catalog.VariantId));

        // Assert
        (await Client.GetCartAsync(Get(owner))).Items.Should().ContainSingle();
    }

    [Fact]
    public async Task RemoveCartItem_WhenBuyerHasNoCart_ShouldFailWithNotFoundAndCreateNoCart()
    {
        // Arrange
        var buyer = Guid.NewGuid();

        // Act
        var failure = await FailureOf(Client.RemoveCartItemAsync(Remove(buyer, Guid.NewGuid())));

        // Assert
        using var _ = new AssertionScope();
        failure.ShouldBe(StatusCode.NotFound, CartErrors.NotFound());
        (await ReadCartFromDbAsync(buyer)).Should().BeNull();
    }

    [Fact]
    public async Task RemoveCartItem_WhenIdsAreEmptyGuids_ShouldFailWithInvalidArgumentAndKeepCart()
    {
        // Arrange
        var (buyer, _) = await CartWithItemsAsync(1);

        // Act
        var failure = await FailureOf(Client.RemoveCartItemAsync(Remove(Guid.Empty, Guid.Empty)));

        // Assert
        using var _ = new AssertionScope();
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
        failure.Trailers.Get("validation-errors-bin").Should().NotBeNull();
        (await Client.GetCartAsync(Get(buyer))).Items.Should().ContainSingle();
    }

    [Theory]
    [InlineData("", "ok")]
    [InlineData("not-a-guid", "ok")]
    [InlineData("ok", "")]
    [InlineData("ok", "123")]
    public async Task RemoveCartItem_WhenIdIsMalformed_ShouldFailWithInvalidArgument(string buyerId, string variantId)
    {
        // Arrange
        var request = Remove(Guid.NewGuid(), Guid.NewGuid());
        if (buyerId != "ok") request.BuyerId = buyerId;
        if (variantId != "ok") request.VariantId = variantId;

        // Act
        var failure = await FailureOf(Client.RemoveCartItemAsync(request));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task RemoveCartItem_WhenDifferentItemsAreRemovedInParallel_ShouldNeverLoseARemoval()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(6);

        // Act
        var results = await Task.WhenAll(catalogs.Select(async catalog =>
        {
            try { await Client.RemoveCartItemAsync(Remove(buyer, catalog.VariantId)); return (catalog, (RpcException?)null); }
            catch (RpcException e) { return (catalog, e); }
        }));

        // Assert
        results.Where(r => r.Item2 is not null).Select(r => r.Item2!)
            .Should().OnlyContain(e => e.StatusCode == StatusCode.Aborted);

        var remaining = (await ReadCartFromDbAsync(buyer))!.Items.Select(i => i.VariantId).ToHashSet();
        var removed = results.Where(r => r.Item2 is null).Select(r => r.catalog.VariantId);
        using var _ = new AssertionScope();
        removed.Should().OnlyContain(id => !remaining.Contains(id));
        remaining.Count.Should().Be(6 - removed.Count());
    }

    [Fact]
    public async Task RemoveCartItem_ShouldReturnFullCartContractFields()
    {
        // Arrange
        var (buyer, catalogs) = await CartWithItemsAsync(2);

        // Act
        var response = await Client.RemoveCartItemAsync(Remove(buyer, catalogs[0].VariantId));

        // Assert
        var item = response.Items.Single();
        using var _ = new AssertionScope();
        response.CartId.Should().NotBeNullOrEmpty();
        response.BuyerId.Should().Be(buyer.ToString());
        response.Market.Should().Be("DE");
        response.IsAnonymous.Should().BeTrue();
        response.IsEmpty.Should().BeFalse();
        item.ProductId.Should().Be(catalogs[1].ProductId.ToString());
        item.VendorId.Should().Be(catalogs[1].VendorId.ToString());
        item.IsAvailable.Should().BeTrue();
    }
}
