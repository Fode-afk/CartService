using CartService.Domain.Errors;
using FluentAssertions;
using FluentAssertions.Execution;
using Grpc.Core;
using migApp.Shared.Domain.Errors;
using migApp.Shared.Domain.ValueObjects;
using System.Text.Json;

namespace CartService.FunctionalTests.Endpoints;

[Collection(ApiCollection.Name)]
public class AddCartItemApiTests(ApiFixture api) : ApiTestBase(api)
{
    [Fact]
    public async Task AddCartItem_ForNewBuyer_ShouldCreateAnonymousCartAndReturnItWithItem()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(available: 10);
        var buyer = Guid.NewGuid();

        // Act
        var response = await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, quantity: 3));

        // Assert
        using var _ = new AssertionScope();
        response.BuyerId.Should().Be(buyer.ToString());
        response.CartId.Should().NotBeNullOrEmpty();
        response.Market.Should().Be("DE");
        response.IsAnonymous.Should().BeTrue();
        response.IsEmpty.Should().BeFalse();

        var item = response.Items.Should().ContainSingle().Subject;
        item.VariantId.Should().Be(catalog.VariantId.ToString());
        item.ProductId.Should().Be(catalog.ProductId.ToString());
        item.VendorId.Should().Be(catalog.VendorId.ToString());
        item.Quantity.Should().Be(3);
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
    }

    [Fact]
    public async Task AddCartItem_ShouldPersistCartExactlyAsReturned()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();

        // Act
        var response = await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2));

        // Assert
        var stored = await ReadCartFromDbAsync(buyer);
        using var _ = new AssertionScope();
        stored.Should().NotBeNull();
        stored!.Id.ToString().Should().Be(response.CartId);
        stored.Items.Should().ContainSingle().Which.Quantity.Value.Should().Be(2);
    }

    [Fact]
    public async Task AddCartItem_TwiceForSameVariant_ShouldSumQuantityInsteadOfAddingSecondItem()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(available: 10);
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2));

        // Act
        var response = await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 3));

        // Assert
        response.Items.Should().ContainSingle().Which.Quantity.Should().Be(5);
    }

    [Fact]
    public async Task AddCartItem_ForExistingCart_ShouldIgnoreMarketFromRequest()
    {
        // Arrange
        var first = await SeedCatalogAsync(markets: [Market.DE]);
        var second = await SeedCatalogAsync(markets: [Market.DE]);
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, first.VariantId, market: "DE"));

        // Act
        var response = await Client.AddCartItemAsync(Add(buyer, second.VariantId, market: "BY"));

        // Assert
        response.Market.Should().Be("DE");
        response.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task AddCartItem_ShouldNotAffectCartsOfOtherBuyers()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        var other = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(other, catalog.VariantId, 4));

        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 1));

        // Act
        var otherCart = await Client.GetCartAsync(Get(other));

        // Assert
        otherCart.Items.Single().Quantity.Should().Be(4);
    }

    [Fact]
    public async Task AddCartItem_WhenVariantIsUnknown_ShouldFailWithNotFoundAndCreateNoCart()
    {
        // Arrange
        var buyer = Guid.NewGuid();
        
        // Act
        var failure = await FailureOf(Client.AddCartItemAsync(Add(buyer, Guid.NewGuid())));

        // Assert
        using var _ = new AssertionScope();
        failure.ShouldBe(StatusCode.NotFound, ProductVariantSnapshotErrors.NotFound());
        (await ReadCartFromDbAsync(buyer)).Should().BeNull();
    }

    [Fact]
    public async Task AddCartItem_WhenProductIsHidden_ShouldFailAsNotFound()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(visible: false);

        // Act
        var failure = await FailureOf(Client.AddCartItemAsync(Add(Guid.NewGuid(), catalog.VariantId)));

        // Assert
        failure.ShouldBe(StatusCode.NotFound, ProductSnapshotErrors.NotFound());
    }

    [Fact]
    public async Task AddCartItem_WhenProductIsNotSoldInMarket_ShouldFailAndCreateNoCart()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(markets: [Market.BY]);
        var buyer = Guid.NewGuid();

        // Act
        var failure = await FailureOf(Client.AddCartItemAsync(Add(buyer, catalog.VariantId, market: "DE")));

        // Assert
        using var _ = new AssertionScope();
        failure.ShouldBe(StatusCode.FailedPrecondition, CartErrors.NotAvailableInMarket());
        (await ReadCartFromDbAsync(buyer)).Should().BeNull();
    }

    [Fact]
    public async Task AddCartItem_WhenQuantityExceedsStock_ShouldFailWithInvalidArgument()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(available: 2);

        // Act
        var failure = await FailureOf(Client.AddCartItemAsync(Add(Guid.NewGuid(), catalog.VariantId, 3)));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task AddCartItem_WhenSumExceedsStock_ShouldFailAndKeepPreviousQuantity()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(available: 5);
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 4));

        // Act
        var failure = await FailureOf(Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2)));

        // Assert
        using var _ = new AssertionScope();
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
        (await Client.GetCartAsync(Get(buyer))).Items.Single().Quantity.Should().Be(4);
    }

    [Fact]
    public async Task AddCartItem_WhenMarketIsInvalidForNewBuyer_ShouldFailAndCreateNoCart()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();

        // Act
        var failure = await FailureOf(Client.AddCartItemAsync(Add(buyer, catalog.VariantId, market: "XX")));

        // Assert
        using var _ = new AssertionScope();
        failure.ShouldBe(StatusCode.InvalidArgument, MarketErrors.UnsupportedMarket());
        (await ReadCartFromDbAsync(buyer)).Should().BeNull();
    }

    [Fact]
    public async Task AddCartItem_WhenQuantityExceedsStock_ShouldExposeMaxInErrorDetails()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(available: 2);
        var failure = await FailureOf(Client.AddCartItemAsync(Add(Guid.NewGuid(), catalog.VariantId, 3)));

        // Act
        var details = JsonDocument.Parse(failure.Trailers.Get("error-details-bin")!.ValueBytes);

        // Assert
        details.RootElement.GetProperty("max").GetInt32().Should().Be(2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AddCartItem_WhenQuantityIsNotPositive_ShouldFailWithInvalidArgument(int quantity)
    {
        // Arrange
        var catalog = await SeedCatalogAsync();

        // Act
        var failure = await FailureOf(Client.AddCartItemAsync(Add(Guid.NewGuid(), catalog.VariantId, quantity)));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task AddCartItem_WhenIdsAreEmptyGuids_ShouldFailWithInvalidArgument()
    {
        // Act
        var failure = await FailureOf(Client.AddCartItemAsync(Add(Guid.Empty, Guid.Empty)));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    public async Task AddCartItem_WhenBuyerIdIsMalformed_ShouldFailWithInvalidArgument(string buyerId)
    {
        // Arrange
        var request = Add(Guid.NewGuid(), Guid.NewGuid());
        request.BuyerId = buyerId;

        // Act
        var failure = await FailureOf(Client.AddCartItemAsync(request));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task AddCartItem_WhenVariantIdIsMalformed_ShouldFailWithInvalidArgument()
    {
        // Arrange
        var request = Add(Guid.NewGuid(), Guid.NewGuid());
        request.VariantId = "123";

        // Act
        var failure = await FailureOf(Client.AddCartItemAsync(request));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }
}
