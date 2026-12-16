using CartService.Application.Features.Commands.MergeCart;
using CartService.Domain.DomainEvents;
using CartService.Domain.Errors;
using CartService.Domain.Primitives;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore.Diagnostics;
using migApp.Shared.Domain.ValueObjects;
using migApp.Shared.Results;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.Commands.MergeCart;

[Collection(DatabaseCollection.Name)]
public class MergeCartCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    public enum CatalogGap { ProductMissing, ProductHidden, InventoryMissing, NotInCartMarket }

    private sealed record Line(Guid ProductId, Guid VariantId, Guid VendorId);

    private async Task<Result> HandleAsync(
        MergeCartCommand command,
        RecordingDomainEventsDispatcher? dispatcher = null,
        params IInterceptor[] interceptors)
    {
        await using var context = dispatcher is null
            ? Db.CreateContext(interceptors)
            : Db.CreateContext(dispatcher, interceptors);

        var handler = new MergeCartCommandHandler(context, Time);

        return await handler.Handle(command, CancellationToken.None);
    }

    private async Task SeedProductAsync(Guid productId, Market[] markets, bool visible = true)
    {
        await using var context = Db.CreateContext();
        context.ProductSnapshots.Add(new ProductSnapshotBuilder()
            .WithProductId(productId)
            .Visible(visible)
            .WithMarkets(markets)
            .Build());
        await context.SaveChangesAsync();
    }

    private async Task<Line> SeedLineAsync(int available = 10, Market[]? markets = null)
    {
        var line = new Line(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await SeedProductAsync(line.ProductId, markets ?? [Market.DE]);
        await SeedInventoryAsync(line.VariantId, available);
        return line;
    }

    private static CartBuilder GuestCart(Guid guestId) => new CartBuilder().WithBuyerId(guestId).Anonymous();
    private static CartBuilder UserCart(Guid userId) => new CartBuilder().WithBuyerId(userId);

    [Fact]
    public async Task Handle_WhenGuestItemIsNew_ShouldAddCopyToUserCartAndRemoveGuestCart()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync();
        var userCart = UserCart(userId).WithItem(Guid.NewGuid()).Build();
        await SeedCartAsync(userCart);
        await SeedCartAsync(GuestCart(guestId).WithItem(line.ProductId, 3, line.VariantId, line.VendorId).Build());

        // Act
        var result = await HandleAsync(new(guestId, userId));

        // Assert
        var cart = await ReadCartAsync(userId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Items.Should().HaveCount(2);

        var item = cart.Items.Single(i => i.VariantId == line.VariantId);
        item.ProductId.Should().Be(line.ProductId);
        item.VendorId.Should().Be(line.VendorId);
        item.Quantity.Should().Be(Qty.Of(3));
        item.AddedAt.Should().Be(Now);

        cart.UpdatedAt.Should().Be(Now);
        cart.Version.Should().Be(userCart.Version + 1);
        (await ReadCartAsync(guestId)).Should().BeNull();
        (await CountCartItemsAsync()).Should().Be(2);
    }

    [Theory]
    [InlineData(2, 3, 10, 5)]
    [InlineData(2, 3, 5, 5)]
    [InlineData(2, 3, 4, 4)]
    public async Task Handle_WhenVariantIsInBothCarts_ShouldSumQuantitiesCappedAtAvailable(
        int existing, int guest, int available, int expected)
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync(available);
        await SeedCartAsync(UserCart(userId).WithItem(line.ProductId, existing, line.VariantId).Build());
        await SeedCartAsync(GuestCart(guestId).WithItem(line.ProductId, guest, line.VariantId, line.VendorId).Build());

        // Act
        var result = await HandleAsync(new(guestId, userId));

        // Assert
        var cart = await ReadCartAsync(userId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        var item = cart!.Items.Should().ContainSingle().Subject;
        item.Quantity.Should().Be(Qty.Of(expected));
        item.UpdatedAt.Should().Be(Now);
        (await ReadCartAsync(guestId)).Should().BeNull();
        (await CountCartItemsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Handle_WhenUserHasNoCart_ShouldCreateNonAnonymousCartWithGuestMarketAndMoveItems()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync(markets: [Market.BY]);
        await SeedCartAsync(GuestCart(guestId)
            .WithMarket(Market.BY)
            .WithItem(line.ProductId, 4, line.VariantId, line.VendorId)
            .Build());

        // Act
        var result = await HandleAsync(new(guestId, userId));

        // Assert
        var cart = await ReadCartAsync(userId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart.Should().NotBeNull();
        cart!.IsAnonymous.Should().BeFalse();
        cart.Market.Should().Be(Market.BY);
        cart.CreatedAt.Should().Be(Now);
        cart.Version.Should().Be(1);
        cart.Items.Should().ContainSingle().Which.Quantity.Should().Be(Qty.Of(4));
        (await ReadCartAsync(guestId)).Should().BeNull();
        (await CountCartsAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData(CatalogGap.ProductMissing)]
    [InlineData(CatalogGap.ProductHidden)]
    [InlineData(CatalogGap.InventoryMissing)]
    [InlineData(CatalogGap.NotInCartMarket)]
    public async Task Handle_WhenGuestItemCannotBeMerged_ShouldSkipItAndLeaveUserCartUnchanged(CatalogGap gap)
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var variantId = Guid.NewGuid();

        if (gap != CatalogGap.ProductMissing)
            await SeedProductAsync(
                productId,
                gap == CatalogGap.NotInCartMarket ? [Market.BY] : [Market.DE],
                visible: gap != CatalogGap.ProductHidden);

        if (gap != CatalogGap.InventoryMissing)
            await SeedInventoryAsync(variantId, 10);

        var userCart = UserCart(userId).WithItem(Guid.NewGuid()).Build();
        await SeedCartAsync(userCart);
        await SeedCartAsync(GuestCart(guestId).WithItem(productId, 2, variantId).Build());

        // Act
        var result = await HandleAsync(new(guestId, userId));

        // Assert
        var cart = await ReadCartAsync(userId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Items.Should().ContainSingle();
        cart.Version.Should().Be(userCart.Version);
        cart.UpdatedAt.Should().Be(userCart.UpdatedAt);
        (await ReadCartAsync(guestId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenGuestCartMarketDiffersFromUserCartMarket_ShouldApplyUserCartMarket()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync(markets: [Market.BY]);
        await SeedCartAsync(UserCart(userId).WithMarket(Market.DE).WithItem(Guid.NewGuid()).Build());
        await SeedCartAsync(GuestCart(guestId).WithMarket(Market.BY)
            .WithItem(line.ProductId, 2, line.VariantId, line.VendorId).Build());

        // Act
        await HandleAsync(new(guestId, userId));

        // Assert
        var cart = await ReadCartAsync(userId);
        using var _ = new AssertionScope();
        cart!.Market.Should().Be(Market.DE);
        cart.Items.Should().NotContain(i => i.VariantId == line.VariantId);
    }

    [Fact]
    public async Task Handle_WhenNothingCanBeMergedAndUserHasNoCart_ShouldCreateEmptyUserCart()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        await SeedCartAsync(GuestCart(guestId).WithItem(Guid.NewGuid()).Build());

        // Act
        var result = await HandleAsync(new(guestId, userId));

        // Assert
        var cart = await ReadCartAsync(userId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Items.Should().BeEmpty();
        cart.Version.Should().Be(0);
        (await ReadCartAsync(guestId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenGuestCartDoesNotExist_ShouldReturnSuccessAndNotChangeUserCart()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var userCart = UserCart(userId).WithItems(2).Build();
        await SeedCartAsync(userCart);

        // Act
        var result = await HandleAsync(new(Guid.NewGuid(), userId));

        // Assert
        var cart = await ReadCartAsync(userId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Items.Should().HaveCount(2);
        cart.Version.Should().Be(userCart.Version);
    }

    [Fact]
    public async Task Handle_WhenNeitherCartExists_ShouldReturnSuccessAndNotCreateCart()
    {
        // Act
        var result = await HandleAsync(new(Guid.NewGuid(), Guid.NewGuid()));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenGuestCartIsNotAnonymous_ShouldReturnNotAnonymousAndChangeNothing()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync();
        await SeedCartAsync(new CartBuilder().WithBuyerId(guestId)
            .WithItem(line.ProductId, 2, line.VariantId, line.VendorId).Build());

        // Act
        var result = await HandleAsync(new(guestId, userId));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartErrors.NotAnonymous());
        (await ReadCartAsync(guestId))!.Items.Should().ContainSingle();
        (await ReadCartAsync(userId)).Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenGuestCartIsEmpty_ShouldRemoveItAndNotCreateUserCart()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        await SeedCartAsync(GuestCart(guestId).Build());

        // Act
        var result = await HandleAsync(new(guestId, Guid.NewGuid()));

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenAnonymousBuyerIdEqualsUserId_ShouldNotDestroyCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var line = await SeedLineAsync();
        var existing = GuestCart(buyerId).WithItem(line.ProductId, 2, line.VariantId, line.VendorId).Build();
        await SeedCartAsync(existing);

        // Act
        await HandleAsync(new(buyerId, buyerId));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        cart.Should().NotBeNull();
        cart!.Items.Should().ContainSingle().Which.Quantity.Should().Be(Qty.Of(2));
        cart.Version.Should().Be(existing.Version);
    }

    [Fact]
    public async Task Handle_WhenCalledTwice_ShouldApplyOnlyFirstCall()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync();
        var userCart = UserCart(userId).WithItem(Guid.NewGuid()).Build();
        await SeedCartAsync(userCart);
        await SeedCartAsync(GuestCart(guestId).WithItem(line.ProductId, 2, line.VariantId, line.VendorId).Build());
        await HandleAsync(new(guestId, userId));
        Time.Advance(TimeSpan.FromMinutes(1));

        // Act
        var second = await HandleAsync(new(guestId, userId));

        // Assert
        var cart = await ReadCartAsync(userId);
        using var _ = new AssertionScope();
        second.IsSuccess.Should().BeTrue();
        cart!.Items.Should().HaveCount(2);
        cart.Version.Should().Be(userCart.Version + 1);
        cart.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Handle_ShouldNotTouchCartsOfOtherBuyers()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var strangerId = Guid.NewGuid();
        var line = await SeedLineAsync();
        await SeedCartAsync(GuestCart(guestId).WithItem(line.ProductId, 2, line.VariantId, line.VendorId).Build());
        await SeedCartAsync(UserCart(strangerId).WithItem(line.ProductId, 5, line.VariantId).Build());

        // Act
        await HandleAsync(new(guestId, userId));

        // Assert
        using var _ = new AssertionScope();
        (await ReadCartAsync(strangerId))!.Items.Single().Quantity.Should().Be(Qty.Of(5));
        (await ReadCartAsync(userId))!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenUserCartIsCreatedConcurrently_ShouldReturnConflictAndKeepGuestCart()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync();
        await SeedCartAsync(GuestCart(guestId).WithItem(line.ProductId, 2, line.VariantId, line.VendorId).Build());

        // Act
        var result = await HandleAsync(new(guestId, userId), null, new InsertConflictingCartInterceptor(Db, userId));

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartErrors.Conflict());
        (await ReadCartAsync(guestId))!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenGuestCartIsMerged_ShouldDispatchCartDeletedForGuestPostCommit()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync();
        await SeedCartAsync(UserCart(userId).WithItem(Guid.NewGuid()).Build());
        await SeedCartAsync(GuestCart(guestId).WithItem(line.ProductId, 2, line.VariantId, line.VendorId).Build());
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(guestId, userId), dispatcher);

        // Assert
        var post = dispatcher.PostBatches.Single();
        using var _ = new AssertionScope();
        post.OfType<CartDeletedDomainEvent>().Should().ContainSingle()
            .Which.BuyerId.Should().Be(guestId);
        post.OfType<CartMergedDomainEvent>().Should().ContainSingle()
            .Which.BuyerId.Should().Be(userId);
    }

    [Fact]
    public async Task Handle_WhenGuestCartIsMerged_ShouldDispatchCartDeletedPreCommitToo()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync();
        await SeedCartAsync(UserCart(userId).Build());
        await SeedCartAsync(GuestCart(guestId).WithItem(line.ProductId, 1, line.VariantId, line.VendorId).Build());
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(guestId, userId), dispatcher);

        // Assert
        dispatcher.PreBatches.Single().OfType<CartDeletedDomainEvent>()
            .Should().ContainSingle().Which.BuyerId.Should().Be(guestId);
    }

    [Fact]
    public async Task Handle_WhenNothingCanBeMerged_ShouldStillDispatchCartDeletedForGuest()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        await SeedCartAsync(UserCart(userId).WithItem(Guid.NewGuid()).Build());
        await SeedCartAsync(GuestCart(guestId).WithItem(Guid.NewGuid()).Build());
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(guestId, userId), dispatcher);

        // Assert
        var post = dispatcher.PostBatches.Single();
        using var _ = new AssertionScope();
        post.OfType<CartDeletedDomainEvent>().Should().ContainSingle().Which.BuyerId.Should().Be(guestId);
        post.OfType<CartMergedDomainEvent>().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenUserHasNoCart_ShouldDispatchCreatedMergedAndDeletedEvents()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync();
        await SeedCartAsync(GuestCart(guestId).WithItem(line.ProductId, 2, line.VariantId, line.VendorId).Build());
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(guestId, userId), dispatcher);

        // Assert
        dispatcher.PostBatches.Single().Select(e => (e.GetType(), ((ICartCacheInvalidatingEvent)e).BuyerId))
            .Should().BeEquivalentTo(
            [
                (typeof(CartCreatedDomainEvent), userId),
                (typeof(CartMergedDomainEvent), userId),
                (typeof(CartDeletedDomainEvent), guestId)
            ]);
    }

    [Fact]
    public async Task Handle_WhenGuestCartIsEmpty_ShouldDispatchOnlyCartDeleted()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        await SeedCartAsync(GuestCart(guestId).Build());
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(guestId, Guid.NewGuid()), dispatcher);

        // Assert
        dispatcher.PostBatches.Single().Should().ContainSingle()
            .Which.Should().BeOfType<CartDeletedDomainEvent>().Which.BuyerId.Should().Be(guestId);
    }

    [Fact]
    public async Task Handle_WhenGuestCartIsNotAnonymous_ShouldNotDispatchAnyEvents()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(guestId).WithItem(Guid.NewGuid()).Build());
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(guestId, Guid.NewGuid()), dispatcher);

        // Assert
        dispatcher.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_WhenThereIsNothingToMerge_ShouldNotDispatchCartDeleted(bool guestMissing)
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(GuestCart(buyerId).WithItem(Guid.NewGuid()).Build());
        var command = guestMissing ? new MergeCartCommand(Guid.NewGuid(), buyerId) : new(buyerId, buyerId);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(command, dispatcher);

        // Assert
        dispatcher.PostBatches.SelectMany(b => b).OfType<CartDeletedDomainEvent>().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSaveConflicts_ShouldNotDispatchPostCommitEvents()
    {
        // Arrange
        var guestId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var line = await SeedLineAsync();
        await SeedCartAsync(GuestCart(guestId).WithItem(line.ProductId, 2, line.VariantId, line.VendorId).Build());
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(guestId, userId), dispatcher, new InsertConflictingCartInterceptor(Db, userId));

        // Assert
        dispatcher.PostBatches.Should().BeEmpty();
    }
}