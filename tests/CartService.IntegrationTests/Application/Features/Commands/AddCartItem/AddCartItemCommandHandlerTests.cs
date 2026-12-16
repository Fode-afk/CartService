using CartService.Application.Features.Commands.AddCartItem;
using CartService.Domain.Errors;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.Commands.AddCartItem;

[Collection(DatabaseCollection.Name)]
public class AddCartItemCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private sealed record Catalog(Guid ProductId, Guid VariantId, Guid VendorId);

    private async Task<Catalog> SeedCatalogAsync(
        Market[]? markets = null,
        int available = 10,
        bool productVisible = true,
        bool withProduct = true,
        bool withVariant = true,
        bool withInventory = true,
        bool variantDeleted = false)
    {
        var catalog = new Catalog(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var context = Db.CreateContext();

        if (withProduct)
            context.ProductSnapshots.Add(new ProductSnapshotBuilder()
                .WithProductId(catalog.ProductId)
                .WithVendorId(catalog.VendorId)
                .Visible(productVisible)
                .WithMarkets(markets ?? [Market.DE])
                .Build());

        if (withVariant)
        {
            var variant = new ProductVariantSnapshotBuilder()
                .WithVariantId(catalog.VariantId)
                .WithProductId(catalog.ProductId);

            if (variantDeleted)
                variant.DeletedAt(Now.AddHours(-1));

            context.ProductVariantSnapshots.Add(variant.Build());
        }

        if (withInventory)
            context.ProductVariantInventorySnapshots.Add(new ProductVariantInventorySnapshotBuilder()
                .WithVariantId(catalog.VariantId)
                .WithQuantity(available)
                .Build());

        await context.SaveChangesAsync();
        return catalog;
    }

    private async Task<Result> HandleAsync(AddCartItemCommand command, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        var handler = new AddCartItemCommandHandler(context, Time);

        return await handler.Handle(command, CancellationToken.None);
    }

    private static AddCartItemCommand Command(
        Guid buyerId, Catalog catalog, int quantity = 2, string market = "DE") =>
        new(buyerId, catalog.VariantId, quantity, market);

    [Fact]
    public async Task Handle_WhenBuyerHasNoCart_ShouldCreateCartWithRequestedMarketAndAddItem()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync(markets: [Market.DE]);

        // Act
        var result = await HandleAsync(Command(buyerId, catalog, quantity: 3, market: "DE"));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Should().NotBeNull();
        cart!.Market.Should().Be(Market.DE);
        cart.CreatedAt.Should().Be(Now);

        var item = cart.Items.Should().ContainSingle().Subject;
        item.VariantId.Should().Be(catalog.VariantId);
        item.ProductId.Should().Be(catalog.ProductId);
        item.VendorId.Should().Be(catalog.VendorId);
        item.Quantity.Should().Be(Qty.Of(3));
        item.AddedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Handle_WhenBuyerHasNoCart_ShouldCreateAnonymousCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync();

        // Act
        await HandleAsync(Command(buyerId, catalog));

        // Assert
        (await ReadCartAsync(buyerId))!.IsAnonymous.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("XX")]
    [InlineData("DEU")]
    public async Task Handle_WhenBuyerHasNoCartAndMarketIsInvalid_ShouldReturnFailureAndNotCreateCart(string market)
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync();

        // Act
        var result = await HandleAsync(Command(buyerId, catalog, market: market));

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        (await ReadCartAsync(buyerId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenBuyerHasCart_ShouldAddItemToExistingCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync();
        var existing = new CartBuilder().WithBuyerId(buyerId).WithMarket(Market.DE).WithItem(Guid.NewGuid()).Build();
        await SeedCartAsync(existing);

        // Act
        var result = await HandleAsync(Command(buyerId, catalog));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Id.Should().Be(existing.Id);
        cart.Items.Should().HaveCount(2);
        cart.Items.Should().Contain(i => i.VariantId == catalog.VariantId);
    }

    [Fact]
    public async Task Handle_WhenBuyerHasCart_ShouldIgnoreMarketFromRequest()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync(markets: [Market.DE]);
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithMarket(Market.DE).Build());

        // Act
        var result = await HandleAsync(Command(buyerId, catalog, market: "not-a-market"));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Market.Should().Be(Market.DE);
    }

    [Fact]
    public async Task Handle_WhenVariantIsAlreadyInCart_ShouldIncreaseQuantityInsteadOfAddingNewItem()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync(available: 10);
        await SeedCartAsync(new CartBuilder()
            .WithBuyerId(buyerId)
            .WithMarket(Market.DE)
            .WithItem(catalog.ProductId, quantity: 2, variantId: catalog.VariantId)
            .Build());

        // Act
        var result = await HandleAsync(Command(buyerId, catalog, quantity: 3));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Items.Should().ContainSingle().Which.Quantity.Should().Be(Qty.Of(5));
        cart.Version.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Handle_WhenVariantSnapshotIsMissing_ShouldReturnNotFoundAndNotCreateCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync(withVariant: false);

        // Act
        var result = await HandleAsync(Command(buyerId, catalog));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(ProductVariantSnapshotErrors.NotFound());
        (await ReadCartAsync(buyerId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenVariantSnapshotIsDeleted_ShouldReturnNotFoundAndNotCreateCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync(variantDeleted: true);

        // Act
        var result = await HandleAsync(Command(buyerId, catalog));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(ProductVariantSnapshotErrors.NotFound());
        (await ReadCartAsync(buyerId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenProductSnapshotIsMissing_ShouldReturnProductNotFound()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(withProduct: false);

        // Act
        var result = await HandleAsync(Command(Guid.NewGuid(), catalog));

        // Assert
        result.Error.Should().Be(ProductSnapshotErrors.NotFound());
    }

    [Fact]
    public async Task Handle_WhenProductIsNotVisiblePublicly_ShouldReturnProductNotFoundAndNotCreateCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync(productVisible: false);

        // Act
        var result = await HandleAsync(Command(buyerId, catalog));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(ProductSnapshotErrors.NotFound());
        (await ReadCartAsync(buyerId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenInventorySnapshotIsMissing_ShouldReturnInventoryNotFound()
    {
        // Arrange
        var catalog = await SeedCatalogAsync(withInventory: false);

        // Act
        var result = await HandleAsync(Command(Guid.NewGuid(), catalog));

        // Assert
        result.Error.Should().Be(ProductVariantInventorySnapshotErrors.NotFound());
    }

    [Fact]
    public async Task Handle_WhenProductIsNotAvailableInCartMarket_ShouldReturnErrorAndNotCreateCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync(markets: [Market.BY]);

        // Act
        var result = await HandleAsync(Command(buyerId, catalog, market: "DE"));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartErrors.NotAvailableInMarket());
        (await ReadCartAsync(buyerId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenQuantityExceedsAvailable_ShouldReturnErrorAndNotCreateCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync(available: 2);

        // Act
        var result = await HandleAsync(Command(buyerId, catalog, quantity: 3));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.MaxQuantityReached(Qty.Of(2)));
        (await ReadCartAsync(buyerId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenDomainReturnsErrorForExistingCart_ShouldNotChangeStoredCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync(available: 5);
        var existing = new CartBuilder()
            .WithBuyerId(buyerId)
            .WithMarket(Market.DE)
            .WithItem(catalog.ProductId, quantity: 4, variantId: catalog.VariantId)
            .Build();
        await SeedCartAsync(existing);

        // Act
        var result = await HandleAsync(Command(buyerId, catalog, quantity: 2));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        cart!.Version.Should().Be(existing.Version);
        cart.Items.Single().Quantity.Should().Be(Qty.Of(4));
    }

    [Fact]
    public async Task Handle_WhenQuantityIsZero_ShouldReturnInvalidQuantityError()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync();

        // Act
        var result = await HandleAsync(Command(buyerId, catalog, quantity: 0));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.InvalidQuantity());
        (await ReadCartAsync(buyerId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenQuantityIsNegative_ShouldReturnFailureAndNotTouchDatabase()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync();

        // Act
        var result = await HandleAsync(Command(buyerId, catalog, quantity: -1));

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        (await ReadCartAsync(buyerId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenAnotherCartForSameBuyerIsSavedFirst_ShouldReturnConflictError()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync();

        // Act
        var result = await HandleAsync(
            Command(buyerId, catalog),
            new InsertConflictingCartInterceptor(Db, buyerId));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartErrors.Conflict());
        (await ReadCartAsync(buyerId))!.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSaveFailsForExistingCart_ShouldNotSwallowException()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var catalog = await SeedCatalogAsync();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithMarket(Market.DE).Build());

        // Act
        var act = () => HandleAsync(
            Command(buyerId, catalog),
            new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
    }
}