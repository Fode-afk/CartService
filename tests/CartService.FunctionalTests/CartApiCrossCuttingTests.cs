using CartService.Api.Grpc.V1.Protos;
using CartService.Domain.Errors;
using FluentAssertions;
using FluentAssertions.Execution;
using Grpc.Core;
using CartGrpc = CartService.Api.Grpc.V1.Protos.CartService;

namespace CartService.FunctionalTests;

[Collection(ApiCollection.Name)]
public class CartApiCrossCuttingTests(ApiFixture api) : ApiTestBase(api)
{
    [Fact]
    public async Task AddCartItem_WhenCalledInParallel_ShouldNeverLoseAnUpdate()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(available: 100);
        var buyer = Guid.NewGuid();
        await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 1));

        // Act
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            try { await Client.AddCartItemAsync(Add(buyer, catalog.VariantId, 1)); return null; }
            catch (RpcException e) { return e; }
        }));

        // Assert
        var succeeded = results.Count(r => r is null);

        results
            .Where(r => r is not null)
            .Should()
            .AllSatisfy(e =>
                e!.ShouldBe(StatusCode.Aborted, CartErrors.Conflict()));

        var stored = await ReadCartFromDbAsync(buyer);
        stored!.Items.Single().Quantity.Value.Should().Be(1 + succeeded);
    }

    [Fact]
    public async Task ProtoContract_ShouldExposeExpectedMethodsAndFieldNumbers()
    {
        // Arrange
        var methods = CartGrpc.Descriptor.Methods.Select(m => m.Name);

        var cartFields = CartResponse.Descriptor.Fields.InFieldNumberOrder().Select(f => (f.FieldNumber, f.Name));
        var itemFields = CartItemResponse.Descriptor.Fields.InFieldNumberOrder().Select(f => (f.FieldNumber, f.Name));

        // Assert
        using var _ = new AssertionScope();
        methods.Should().BeEquivalentTo(
            "AddCartItem", "ChangeCartItemQuantity", "ClearCart",
            "RemoveCartItem", "RemoveUnavailableCartItems", "GetCart");
        cartFields.Should().Equal(
            (1, "cart_id"), (2, "buyer_id"), (3, "market"), (4, "is_anonymous"), (5, "is_empty"), (6, "items"));
        itemFields.Should().Equal(
            (1, "variant_id"), (2, "product_id"), (3, "vendor_id"),
            (4, "quantity"), (5, "is_available"), (6, "suspension_reasons"));
    }
}