using CartService.Api.Grpc.V1.Protos;
using CartService.Domain.Enums;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Grpc.Core;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.FunctionalTests.Endpoints;

[Collection(ApiCollection.Name)]
public class GetCartApiTests(ApiFixture api) : ApiTestBase(api)
{
    [Fact]
    public async Task GetCart_WhenBuyerHasNoCart_ShouldFailWithNotFound()
    {
        // Act
        var failure = await FailureOf(Client.GetCartAsync(Get(Guid.NewGuid())));

        // Assert
        failure.StatusCode.Should().Be(StatusCode.NotFound);
    }

    [Fact]
    public async Task GetCart_ShouldReturnOnlyCartOfRequestedBuyer()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 1));
        await Client.AddCartItemAsync(Add(Guid.NewGuid(), catalog.VariantId, 5));

        // Act
        var response = await Client.GetCartAsync(Get(buyer));

        // Assert
        response.Items.Should().ContainSingle().Which.Quantity.Should().Be(1);
    }

    [Fact]
    public async Task GetCart_ShouldMapSuspendedItemWithReasonNames()
    {
        // Arrange
        var buyer = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyer).WithMarket(Market.DE)
            .WithSuspendedItem(Guid.NewGuid(), SuspensionReason.MarketUnavailable, 2, variantId)
            .Build());

        // Act
        var response = await Client.GetCartAsync(Get(buyer));

        // Assert
        var item = response.Items.Single();
        using var _ = new AssertionScope();
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().Equal(nameof(SuspensionReason.MarketUnavailable));
        item.Quantity.Should().Be(2);
    }

    [Fact]
    public async Task GetCart_WhenCartIsEmpty_ShouldReturnEmptyItemsAndIsEmptyTrue()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId));
        await Client.ClearCartAsync(new ClearCartRequest { BuyerId = buyer.ToString() });

        // Act
        var response = await Client.GetCartAsync(Get(buyer));

        // Assert
        using var _ = new AssertionScope();
        response.IsEmpty.Should().BeTrue();
        response.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetCart_AfterNotFoundWasCached_ShouldSeeCartCreatedByAddCartItem()
    {
        // Arrange
        var catalog = await SeedCatalogAsync();
        var buyer = Guid.NewGuid();
        await FailureOf(Client.GetCartAsync(Get(buyer)));

        // Act
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId));

        // Assert
        (await Client.GetCartAsync(Get(buyer))).Items.Should().ContainSingle();
    }

    [Fact]
    public async Task GetCart_AfterCartWasCachedAndChanged_ShouldReturnFreshState()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(available: 10);
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 1));
        await Client.GetCartAsync(Get(buyer));

        await Client.ChangeCartItemQuantityAsync(new ChangeCartItemQuantityRequest
        { BuyerId = buyer.ToString(), VariantId = catalog.VariantId.ToString(), Quantity = 7 });

        // Act & Assert
        (await Client.GetCartAsync(Get(buyer))).Items.Single().Quantity.Should().Be(7);
    }

    [Theory]
    [InlineData("change")]
    [InlineData("remove")]
    [InlineData("clear")]
    public async Task EveryMutatingRpc_ShouldInvalidateCachedCart(string operation)
    {
        // Arrange
        var catalog = await SeedCatalogAsync(available: 10);
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 2));
        var warmed = await Client.GetCartAsync(Get(buyer));
        warmed.Items.Should().ContainSingle();

        // Act
        var returned = operation switch
        {
            "change" => await Client.ChangeCartItemQuantityAsync(new ChangeCartItemQuantityRequest
            { BuyerId = buyer.ToString(), VariantId = catalog.VariantId.ToString(), Quantity = 5 }),
            "remove" => await Client.RemoveCartItemAsync(new RemoveCartItemRequest
            { BuyerId = buyer.ToString(), VariantId = catalog.VariantId.ToString() }),
            _ => await Client.ClearCartAsync(new ClearCartRequest { BuyerId = buyer.ToString() })
        };

        // Assert
        var fresh = await Client.GetCartAsync(Get(buyer));
        using var _ = new AssertionScope();
        fresh.Should().BeEquivalentTo(returned);
        fresh.Should().NotBeEquivalentTo(warmed);
    }
}