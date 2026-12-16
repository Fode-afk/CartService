using CartService.Domain.Enums;
using CartService.Domain.Errors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Grpc.Core;
using migApp.Shared.Domain.ValueObjects;
using System.Text.Json;

namespace CartService.FunctionalTests.Endpoints;

[Collection(ApiCollection.Name)]
public class ChangeCartItemQuantityApiTests(ApiFixture api) : ApiTestBase(api)
{
    private async Task<(Guid Buyer, Catalog Catalog)> CartWithItemAsync(int quantity = 2, int stock = 10)
    {
        var catalog = await SeedCatalogAsync(available: stock);
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, quantity));
        return (buyer, catalog);
    }

    [Theory]
    [InlineData(2, 5, 10)]
    [InlineData(5, 2, 10)]
    [InlineData(2, 10, 10)]
    public async Task ChangeCartItemQuantity_WithValidQuantity_ShouldReturnCartWithNewQuantity(
        int current, int target, int stock)
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(current, stock);

        // Act
        var response = await Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, target));

        // Assert
        using var _ = new AssertionScope();
        response.BuyerId.Should().Be(buyer.ToString());
        var item = response.Items.Should().ContainSingle().Subject;
        item.VariantId.Should().Be(catalog.VariantId.ToString());
        item.Quantity.Should().Be(target);
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
    }

    [Fact]
    public async Task ChangeCartItemQuantity_ShouldPersistChangeAndBumpVersionOnce()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2);
        var before = await ReadCartFromDbAsync(buyer);

        // Act
        await Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 6));

        // Assert
        var stored = await ReadCartFromDbAsync(buyer);
        using var _ = new AssertionScope();
        stored!.Items.Single().Quantity.Value.Should().Be(6);
        stored.Version.Should().Be(before!.Version + 1);
        stored.UpdatedAt.Should().Be(Time.GetUtcNow());
    }

    [Fact]
    public async Task ChangeCartItemQuantity_ShouldReturnSameStateAsFollowingGetCart()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2);
        await Client.GetCartAsync(Get(buyer));

        // Act
        var returned = await Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 7));

        // Assert
        (await Client.GetCartAsync(Get(buyer))).Should().BeEquivalentTo(returned);
        returned.Items.Single().Quantity.Should().Be(7);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_ShouldChangeOnlyRequestedItem()
    {
        // Arrange
        var first = await SeedCatalogAsync();
        var second = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, first.VariantId, 2));
        await Client.AddCartItemAsync(Add(buyer, second.VariantId, 4));

        // Act
        var response = await Client.ChangeCartItemQuantityAsync(Change(buyer, first.VariantId, 9));

        // Assert
        using var _ = new AssertionScope();
        response.Items.Should().HaveCount(2);
        response.Items.Single(i => i.VariantId == first.VariantId.ToString()).Quantity.Should().Be(9);
        response.Items.Single(i => i.VariantId == second.VariantId.ToString()).Quantity.Should().Be(4);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_ShouldNotAffectCartsOfOtherBuyers()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        var other = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2));
        await Client.AddCartItemAsync(Add(other, catalog.VariantId, 3));

        // Act
        await Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 8));

        // Assert
        (await Client.GetCartAsync(Get(other))).Items.Single().Quantity.Should().Be(3);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenQuantityIsTheSame_ShouldSucceedWithoutChangingCart()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(3);
        var before = await ReadCartFromDbAsync(buyer);

        // Act
        var response = await Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 3));

        // Assert
        var stored = await ReadCartFromDbAsync(buyer);
        using var _ = new AssertionScope();
        response.Items.Single().Quantity.Should().Be(3);
        stored!.Version.Should().Be(before!.Version);
        stored.UpdatedAt.Should().Be(before.UpdatedAt);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenSameRequestIsRepeated_ShouldBeIdempotent()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2);
        var request = Change(buyer, catalog.VariantId, 6);

        // Act
        var first = await Client.ChangeCartItemQuantityAsync(request);
        var versionAfterFirst = (await ReadCartFromDbAsync(buyer))!.Version;
        var second = await Client.ChangeCartItemQuantityAsync(request);

        // Assert
        using var _ = new AssertionScope();
        second.Should().BeEquivalentTo(first);
        (await ReadCartFromDbAsync(buyer))!.Version.Should().Be(versionAfterFirst);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenQuantityExceedsStock_ShouldFailAndKeepCartUnchanged()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2, stock: 5);

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 6)));

        // Assert
        using var _ = new AssertionScope();
        failure.ShouldBe(StatusCode.InvalidArgument, CartItemErrors.MaxQuantityReached(Qty.Of(5)));
        (await Client.GetCartAsync(Get(buyer))).Items.Single().Quantity.Should().Be(2);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenQuantityExceedsStock_ShouldExposeMaxInErrorDetails()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2, stock: 5);

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 6)));

        // Assert
        var details = JsonDocument.Parse(failure.Trailers.Get("error-details-bin")!.ValueBytes);
        details.RootElement.GetProperty("max").GetInt32().Should().Be(5);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenStockDroppedBelowCartQuantity_ShouldAllowDecrease()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(5, stock: 10);
        await SetStockAsync(catalog.VariantId, 3);

        // Act
        var response = await Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 3));

        // Assert
        response.Items.Single().Quantity.Should().Be(3);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenStockDroppedBelowCartQuantity_ShouldRejectIncrease()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2, stock: 10);
        await SetStockAsync(catalog.VariantId, 1);

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 3)));

        // Assert
        failure.ShouldBe(StatusCode.InvalidArgument, CartItemErrors.MaxQuantityReached(Qty.Of(1)));
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenInventorySnapshotIsMissing_ShouldFailWithNotFound()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2);
        await using (var context = Db.CreateContext())
        {
            context.ProductVariantInventorySnapshots.RemoveRange(context.ProductVariantInventorySnapshots);
            await context.SaveChangesAsync();
        }

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 3)));

        // Assert
        failure.ShouldBe(StatusCode.NotFound, ProductVariantInventorySnapshotErrors.NotFound());
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenQuantityIsZero_ShouldRemoveOnlyThatItem()
    {
        // Arrange
        var first = await SeedCatalogAsync();
        var second = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, first.VariantId, 2));
        await Client.AddCartItemAsync(Add(buyer, second.VariantId, 4));

        // Act
        var response = await Client.ChangeCartItemQuantityAsync(Change(buyer, first.VariantId, 0));

        // Assert
        using var _ = new AssertionScope();
        response.Items.Should().ContainSingle().Which.VariantId.Should().Be(second.VariantId.ToString());
        (await ReadCartFromDbAsync(buyer))!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenLastItemIsRemovedByZero_ShouldReturnEmptyCartThatStillExists()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2);

        // Act
        var response = await Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 0));

        // Assert
        using var _ = new AssertionScope();
        response.IsEmpty.Should().BeTrue();
        response.Items.Should().BeEmpty();
        response.CartId.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenQuantityIsZero_ShouldNotRequireInventoryData()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2);
        await using (var context = Db.CreateContext())
        {
            context.ProductVariantInventorySnapshots.RemoveRange(context.ProductVariantInventorySnapshots);
            await context.SaveChangesAsync();
        }

        // Act
        var response = await Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 0));

        // Assert
        response.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenZeroAndVariantIsNotInCart_ShouldFailWithNotFound()
    {
        // Arrange
        var (buyer, _) = await CartWithItemAsync(2);

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(buyer, Guid.NewGuid(), 0)));

        // Assert
        failure.ShouldBe(StatusCode.NotFound, CartItemErrors.NotFound());
    }

    private async Task<(Guid Buyer, Guid VariantId)> CartWithSuspendedItemAsync(int quantity = 2)
    {
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyer).WithMarket(Market.DE)
            .WithSuspendedItem(catalog.ProductId, SuspensionReason.OutOfStock, quantity, catalog.VariantId)
            .Build());
        return (buyer, catalog.VariantId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task ChangeCartItemQuantity_WhenItemIsSuspended_ShouldFailWithFailedPrecondition(int target)
    {
        // Arrange
        var (buyer, variantId) = await CartWithSuspendedItemAsync(2);

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(buyer, variantId, target)));

        // Assert
        using var _ = new AssertionScope();
        failure.ShouldBe(StatusCode.FailedPrecondition, CartItemErrors.Unavailable());
        (await Client.GetCartAsync(Get(buyer))).Items.Single().Quantity.Should().Be(2);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenItemIsSuspendedAndQuantityIsTheSame_ShouldSucceed()
    {
        // Arrange
        var (buyer, variantId) = await CartWithSuspendedItemAsync(2);

        // Act
        var response = await Client.ChangeCartItemQuantityAsync(Change(buyer, variantId, 2));

        // Assert
        response.Items.Single().IsAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenSuspendedItemIsRemovedByZero_ShouldSucceed()
    {
        // Arrange
        var (buyer, variantId) = await CartWithSuspendedItemAsync();

        // Act
        var response = await Client.ChangeCartItemQuantityAsync(Change(buyer, variantId, 0));

        // Assert
        response.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenBuyerHasNoCart_ShouldFailWithNotFoundAndCreateNoCart()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 3)));

        // Assert
        using var _ = new AssertionScope();
        failure.ShouldBe(StatusCode.NotFound, CartErrors.NotFound());
        (await ReadCartFromDbAsync(buyer)).Should().BeNull();
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenVariantIsNotInCart_ShouldFailWithNotFoundAndKeepCart()
    {
        // Arrange
        var (buyer, _) = await CartWithItemAsync(2);
        var stranger = await SeedCatalogAsync();

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(buyer, stranger.VariantId, 3)));

        // Assert
        using var _ = new AssertionScope();
        failure.ShouldBe(StatusCode.NotFound, CartItemErrors.NotFound());
        (await Client.GetCartAsync(Get(buyer))).Items.Should().ContainSingle();
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenVariantBelongsOnlyToAnotherBuyersCart_ShouldFailAndNotTouchIt()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var owner = Guid.NewGuid();
        var intruder = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(owner, catalog.VariantId, 2));
        await Client.AddCartItemAsync(Add(intruder, (await SeedCatalogAsync()).VariantId, 1));

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(intruder, catalog.VariantId, 9)));

        // Assert
        using var _ = new AssertionScope();
        failure.StatusCode.Should().Be(StatusCode.NotFound);
        (await Client.GetCartAsync(Get(owner))).Items.Single().Quantity.Should().Be(2);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public async Task ChangeCartItemQuantity_WhenQuantityIsNegative_ShouldFailWithInvalidArgumentAndKeepCart(int quantity)
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2);

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, quantity)));

        // Assert
        using var _ = new AssertionScope();
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
        failure.Trailers.Get("validation-errors-bin").Should().NotBeNull();
        (await Client.GetCartAsync(Get(buyer))).Items.Single().Quantity.Should().Be(2);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenQuantityIsNegativeAndCartDoesNotExist_ShouldFailWithInvalidArgumentFirst()
    {
        // Act
        var failure = await FailureOf(
            Client.ChangeCartItemQuantityAsync(Change(Guid.NewGuid(), Guid.NewGuid(), -1)));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenIdsAreEmptyGuids_ShouldFailWithInvalidArgument()
    {
        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(Change(Guid.Empty, Guid.Empty, 1)));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Theory]
    [InlineData("", "ok")]
    [InlineData("not-a-guid", "ok")]
    [InlineData("ok", "")]
    [InlineData("ok", "123")]
    public async Task ChangeCartItemQuantity_WhenIdIsMalformed_ShouldFailWithInvalidArgument(
        string buyerId, string variantId)
    {
        // Arrange
        var request = Change(Guid.NewGuid(), Guid.NewGuid(), 1);
        if (buyerId != "ok") request.BuyerId = buyerId;
        if (variantId != "ok") request.VariantId = variantId;

        // Act
        var failure = await FailureOf(Client.ChangeCartItemQuantityAsync(request));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_WhenCalledInParallel_ShouldEndInOneOfRequestedValuesWithoutErrorsOtherThanConflict()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(1, stock: 100);
        var targets = Enumerable.Range(2, 8).ToArray();

        // Act
        var results = await Task.WhenAll(targets.Select(async target =>
        {
            try { await Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, target)); return (target, (RpcException?)null); }
            catch (RpcException e) { return (target, e); }
        }));

        // Assert
        var succeeded = results.Where(r => r.Item2 is null).Select(r => r.target).ToArray();
        results.Where(r => r.Item2 is not null).Select(r => r.Item2!)
            .Should().OnlyContain(e => e.StatusCode == StatusCode.Aborted);

        var stored = (await ReadCartFromDbAsync(buyer))!.Items.Single().Quantity.Value;
        using var _ = new AssertionScope();
        succeeded.Should().NotBeEmpty();
        succeeded.Should().Contain(stored);
    }

    [Fact]
    public async Task ChangeCartItemQuantity_ShouldReturnFullCartContractFields()
    {
        // Arrange
        var (buyer, catalog) = await CartWithItemAsync(2);

        // Act
        var response = await Client.ChangeCartItemQuantityAsync(Change(buyer, catalog.VariantId, 4));

        // Assert
        var item = response.Items.Single();
        using var _ = new AssertionScope();
        response.CartId.Should().NotBeNullOrEmpty();
        response.BuyerId.Should().Be(buyer.ToString());
        response.Market.Should().Be("DE");
        response.IsAnonymous.Should().BeTrue();
        response.IsEmpty.Should().BeFalse();
        item.ProductId.Should().Be(catalog.ProductId.ToString());
        item.VendorId.Should().Be(catalog.VendorId.ToString());
    }
}