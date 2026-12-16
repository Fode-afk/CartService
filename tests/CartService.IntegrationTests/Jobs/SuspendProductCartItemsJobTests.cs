using CartService.Application.Interfaces.Metrics;
using CartService.Domain.DomainEvents;
using CartService.Domain.Enums;
using CartService.Domain.Models;
using CartService.Domain.Snapshots;
using CartService.Infrastructure.Jobs;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using migApp.Shared.Domain.ValueObjects;
using NSubstitute;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Jobs;

[Collection(DatabaseCollection.Name)]
public class SuspendProductCartItemsJobTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private const int SmallBatch = 2;

    private readonly ICartMetrics _metrics = Substitute.For<ICartMetrics>();

    private async Task RunAsync(
        Guid productId,
        RecordingDomainEventsDispatcher? dispatcher = null,
        CancellationToken ct = default,
        int batchSize = 100,
        int maxAttempts = 3,
        IInterceptor[]? interceptors = null)
    {
        await using var context = dispatcher is null
            ? Db.CreateContext(interceptors ?? [])
            : Db.CreateContext(dispatcher, interceptors ?? []);

        var options = new SuspendProductCartItemsOptions
        {
            BatchSize = batchSize,
            MaxConcurrencyAttempts = maxAttempts
        };

        await new SuspendProductCartItemsJob(context, _metrics, Options.Create(options), Time)
            .Execute(productId, ct);
    }

    private async Task SeedProductAsync(Guid productId, bool visible)
    {
        await using var context = Db.CreateContext();
        context.ProductSnapshots.Add(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(visible).WithMarkets(Market.DE).Build());
        await context.SaveChangesAsync();
    }

    private async Task SeedDeletedProductAsync(Guid productId, bool tombstone)
    {
        await using var context = Db.CreateContext();
        context.ProductSnapshots.Add(tombstone
            ? ProductSnapshot.CreateTombstone(productId, Now.AddMinutes(-5), version: 7)
            : new ProductSnapshotBuilder().WithProductId(productId).Visible(true).Deleted().Build());
        await context.SaveChangesAsync();
    }

    private async Task<List<Guid>> SeedCartsAsync(
        int count, Guid productId, SuspensionReason? suspendedWith = null,
        Market? market = null, bool anonymous = false)
    {
        var buyers = new List<Guid>();
        await using var context = Db.CreateContext();

        for (var i = 0; i < count; i++)
        {
            var buyerId = Guid.NewGuid();
            buyers.Add(buyerId);

            var builder = new CartBuilder().WithBuyerId(buyerId).WithMarket(market ?? Market.DE).WithoutDomainEvents();
            if (anonymous)
                builder.Anonymous();

            _ = suspendedWith is { } reason
                ? builder.WithSuspendedItem(productId, reason)
                : builder.WithItem(productId);

            context.Carts.Add(builder.Build());
        }

        await context.SaveChangesAsync();
        return buyers;
    }

    private async Task<Cart> CartAsync(Guid buyerId) => (await ReadCartAsync(buyerId))!;

    private static CartItem ItemOf(Cart cart, Guid productId) => cart.Items.Single(i => i.ProductId == productId);

    private int Total(string method) => _metrics.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == method)
        .Sum(c => (int)c.GetArguments()[0]!);

    private async Task<Guid> FirstCartInJobOrderAsync()
    {
        await using var context = Db.CreateContext();
        return await context.Carts.OrderBy(c => c.Id).Select(c => c.BuyerId).FirstAsync();
    }

    private RunOnceBeforeSaveInterceptor UserAddsItemTo(Guid buyerId) => new(async () =>
    {
        await using var other = Db.CreateContext();
        var cart = await other.Carts.Include(c => c.Items).SingleAsync(c => c.BuyerId == buyerId);
        cart.AddItem(Guid.NewGuid(), Guid.NewGuid(), [cart.Market], Guid.NewGuid(), Qty.Of(1), Qty.Of(10), Now);
        await other.SaveChangesAsync();
    });

    [Fact]
    public async Task Execute_WhenProductIsHidden_ShouldSuspendItemWithUnpublishedReason()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyer = (await SeedCartsAsync(1, productId)).Single();
        var before = await CartAsync(buyer);

        // Act
        await RunAsync(productId);

        // Assert
        var cart = await CartAsync(buyer);
        var item = ItemOf(cart, productId);
        using var _ = new AssertionScope();
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.Unpublished);
        item.UpdatedAt.Should().Be(Now);
        item.Quantity.Should().Be(ItemOf(before, productId).Quantity);
        cart.Version.Should().Be(before.Version + 1);
        cart.UpdatedAt.Should().Be(Now);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Execute_WhenProductIsDeleted_ShouldSuspendItems(bool tombstone)
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedDeletedProductAsync(productId, tombstone);
        var buyer = (await SeedCartsAsync(1, productId)).Single();

        // Act
        await RunAsync(productId);

        // Assert
        var item = ItemOf(await CartAsync(buyer), productId);
        using var _ = new AssertionScope();
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.Unpublished);
    }

    [Fact]
    public async Task Execute_WhenSuspending_ShouldKeepOtherReasonsOfItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyer = (await SeedCartsAsync(1, productId, SuspensionReason.OutOfStock)).Single();

        // Act
        await RunAsync(productId);

        // Assert
        ItemOf(await CartAsync(buyer), productId).SuspensionReasons.Should()
            .BeEquivalentTo([SuspensionReason.OutOfStock, SuspensionReason.Unpublished]);
    }

    [Fact]
    public async Task Execute_WhenItemIsAlreadySuspendedAsUnpublished_ShouldNotChangeCart()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyer = (await SeedCartsAsync(1, productId, SuspensionReason.Unpublished)).Single();
        var before = await CartAsync(buyer);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await RunAsync(productId, dispatcher);

        // Assert
        using var _ = new AssertionScope();
        (await CartAsync(buyer)).Version.Should().Be(before.Version);
        dispatcher.Calls.Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenProductIsVisibleAgain_ShouldRestoreUnpublishedItem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: true);
        var buyer = (await SeedCartsAsync(1, productId, SuspensionReason.Unpublished)).Single();

        // Act
        await RunAsync(productId);

        // Assert
        var item = ItemOf(await CartAsync(buyer), productId);
        using var _ = new AssertionScope();
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenProductIsVisibleAndItemHasAnotherReason_ShouldNotRestoreIt()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: true);
        var buyer = (await SeedCartsAsync(1, productId, SuspensionReason.OutOfStock)).Single();
        var before = await CartAsync(buyer);

        // Act
        await RunAsync(productId);

        // Assert
        var cart = await CartAsync(buyer);
        using var _ = new AssertionScope();
        ItemOf(cart, productId).SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        cart.Version.Should().Be(before.Version);
    }

    [Fact]
    public async Task Execute_WhenProductIsVisibleAndItemHasTwoReasons_ShouldRemoveOnlyUnpublished()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: true);
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithMarket(Market.DE)
            .WithSuspendedItem(productId, [SuspensionReason.Unpublished, SuspensionReason.OutOfStock])
            .Build());

        // Act
        await RunAsync(productId);

        // Assert
        var item = ItemOf(await CartAsync(buyerId), productId);
        using var _ = new AssertionScope();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.IsAvailable.Should().BeFalse();
        Total(nameof(ICartMetrics.RecordCartItemsRestored)).Should().Be(1);
    }

    [Fact]
    public async Task Execute_WhenProductIsVisibleAndItemIsAvailable_ShouldDoNothing()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: true);
        var buyer = (await SeedCartsAsync(2, productId)).First();
        var before = await CartAsync(buyer);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await RunAsync(productId, dispatcher);

        // Assert
        using var _ = new AssertionScope();
        (await CartAsync(buyer)).Version.Should().Be(before.Version);
        dispatcher.Calls.Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenProductIsHiddenAndThenShown_ShouldReturnItemsToAvailableState()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyer = (await SeedCartsAsync(1, productId)).Single();

        // Act
        await RunAsync(productId);
        await using (var context = Db.CreateContext())
        {
            var snapshot = await context.ProductSnapshots.SingleAsync(p => p.ProductId == productId);
            snapshot.TryApply(isVisiblePublicly: true, Now, snapshot.Version + 1);
            await context.SaveChangesAsync();
        }
        await RunAsync(productId);

        // Assert
        ItemOf(await CartAsync(buyer), productId).IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_ShouldTouchOnlyItemsOfRequestedProduct()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var otherProduct = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        await SeedProductAsync(otherProduct, visible: false); 
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId)
            .WithItem(productId).WithItem(otherProduct, 3).Build());

        // Act
        await RunAsync(productId);

        // Assert
        var cart = await CartAsync(buyerId);
        using var _ = new AssertionScope();
        ItemOf(cart, productId).IsAvailable.Should().BeFalse();
        ItemOf(cart, otherProduct).IsAvailable.Should().BeTrue();
        ItemOf(cart, otherProduct).Quantity.Should().Be(Qty.Of(3));
    }

    [Fact]
    public async Task Execute_WhenCartHasSeveralVariantsOfProduct_ShouldSuspendAllOfThem()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId)
            .WithItem(productId).WithItem(productId).Build());

        // Act
        await RunAsync(productId);

        // Assert
        var cart = await CartAsync(buyerId);
        using var _ = new AssertionScope();
        cart.Items.Should().HaveCount(2).And.OnlyContain(i => !i.IsAvailable);
        cart.Version.Should().Be(2 + 1);
        Total(nameof(ICartMetrics.RecordCartItemsSuspended)).Should().Be(2);
    }

    [Fact]
    public async Task Execute_ShouldNotTouchCartsWithoutThisProduct()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var strangerId = Guid.NewGuid();
        var stranger = new CartBuilder().WithBuyerId(strangerId).WithItem(Guid.NewGuid()).Build();
        await SeedCartAsync(stranger);

        // Act
        await RunAsync(productId);

        // Assert
        var stored = await CartAsync(strangerId);
        using var _ = new AssertionScope();
        stored.Version.Should().Be(stranger.Version);
        stored.Items.Single().IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_ShouldSuspendItemsInCartsOfAnyMarketAndAnonymousOnes()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var inDe = (await SeedCartsAsync(1, productId, market: Market.DE)).Single();
        var inBy = (await SeedCartsAsync(1, productId, market: Market.BY)).Single();
        var anonymous = (await SeedCartsAsync(1, productId, anonymous: true)).Single();

        // Act
        await RunAsync(productId);

        // Assert
        using var _ = new AssertionScope();
        foreach (var buyer in new[] { inDe, inBy, anonymous })
            ItemOf(await CartAsync(buyer), productId).IsAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task Execute_WhenSnapshotDoesNotExist_ShouldDoNothingAndNotThrow()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var buyer = (await SeedCartsAsync(1, productId)).Single();
        var before = await CartAsync(buyer);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        var act = () => RunAsync(productId, dispatcher);

        // Assert
        await act.Should().NotThrowAsync();
        using var _ = new AssertionScope();
        (await CartAsync(buyer)).Version.Should().Be(before.Version);
        dispatcher.Calls.Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenRunTwice_ShouldApplyOnlyFirstRun()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyer = (await SeedCartsAsync(1, productId)).Single();
        var before = await CartAsync(buyer);

        // Act
        await RunAsync(productId);
        Time.Advance(TimeSpan.FromMinutes(1));
        await RunAsync(productId);

        // Assert
        var cart = await CartAsync(buyer);
        using var _ = new AssertionScope();
        cart.Version.Should().Be(before.Version + 1);
        cart.UpdatedAt.Should().Be(Now);
        Total(nameof(ICartMetrics.RecordCartItemsSuspended)).Should().Be(1);
    }

    [Fact]
    public async Task Execute_WhenItemsSuspended_ShouldDispatchItemsSuspendedEventPerCartPostCommit()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyers = await SeedCartsAsync(3, productId);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await RunAsync(productId, dispatcher);

        // Assert
        var events = dispatcher.PostBatches.Single();
        using var _ = new AssertionScope();
        events.Should().OnlyContain(e => e is CartItemsSuspendedDomainEvent);
        events.Cast<CartItemsSuspendedDomainEvent>().Select(e => e.BuyerId).Should().BeEquivalentTo(buyers);
    }

    [Fact]
    public async Task Execute_WhenItemsRestored_ShouldDispatchItemsRestoredEvent()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: true);
        var buyer = (await SeedCartsAsync(1, productId, SuspensionReason.Unpublished)).Single();
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await RunAsync(productId, dispatcher);

        // Assert
        dispatcher.PostBatches.Single().Should().ContainSingle()
            .Which.Should().BeOfType<CartItemsRestoredDomainEvent>().Which.BuyerId.Should().Be(buyer);
    }

    [Fact]
    public async Task Execute_WhenSuspending_ShouldRecordSuspendedMetricWithReasonAndNoRestored()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        await SeedCartsAsync(2, productId);

        // Act
        await RunAsync(productId);

        // Assert
        using var _ = new AssertionScope();
        _metrics.Received(1).RecordCartItemsSuspended(2, "Unpublished");
        _metrics.DidNotReceive().RecordCartItemsRestored(Arg.Any<int>());
    }

    [Fact]
    public async Task Execute_WhenRestoring_ShouldRecordRestoredMetricAndNoSuspended()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: true);
        await SeedCartsAsync(2, productId, SuspensionReason.Unpublished);

        // Act
        await RunAsync(productId);

        // Assert
        using var _ = new AssertionScope();
        _metrics.Received(1).RecordCartItemsRestored(2);
        _metrics.DidNotReceive().RecordCartItemsSuspended(Arg.Any<int>(), Arg.Any<string>());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task Execute_ShouldSyncEveryCartRegardlessOfBatchBoundaries(int count)
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyers = await SeedCartsAsync(count, productId);

        // Act
        await RunAsync(productId, batchSize: SmallBatch);

        // Assert
        await using var context = Db.CreateContext();
        var carts = await context.Carts.Include(c => c.Items).AsNoTracking()
            .Where(c => buyers.Contains(c.BuyerId)).ToListAsync();
        using var _ = new AssertionScope();
        carts.Should().HaveCount(count);
        carts.Should().OnlyContain(c => c.Items.All(i => !i.IsAvailable));
        Total(nameof(ICartMetrics.RecordCartItemsSuspended)).Should().Be(count);
    }

    [Fact]
    public async Task Execute_ShouldSaveAndDispatchEventsPerBatch()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        await SeedCartsAsync(5, productId);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await RunAsync(productId, dispatcher, batchSize: SmallBatch);

        // Assert
        dispatcher.PostBatches.Select(b => b.Count).Should().Equal(2, 2, 1);
    }

    [Fact]
    public async Task Execute_WhenSomeCartsNeedNoChangeAcrossBatches_ShouldStillReachAllOthers()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        await SeedCartsAsync(4, productId, SuspensionReason.Unpublished);
        await SeedCartsAsync(4, productId);

        // Act
        await RunAsync(productId, batchSize: SmallBatch);

        // Assert
        await using var context = Db.CreateContext();
        var carts = await context.Carts.Include(c => c.Items).AsNoTracking().ToListAsync();
        using var _ = new AssertionScope();
        carts.Should().HaveCount(8).And.OnlyContain(c => c.Items.All(i => !i.IsAvailable));
        Total(nameof(ICartMetrics.RecordCartItemsSuspended)).Should().Be(4); 
    }

    [Fact]
    public async Task Execute_WhenTokenIsAlreadyCancelled_ShouldThrowAndChangeNothing()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyer = (await SeedCartsAsync(1, productId)).Single();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act
        var act = () => RunAsync(productId, ct: cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        ItemOf(await CartAsync(buyer), productId).IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WhenSaveFails_ShouldPropagateAndNotRecordMetrics()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyer = (await SeedCartsAsync(1, productId)).Single();

        // Act
        var act = () => RunAsync(productId, interceptors: [new ThrowOnSaveInterceptor()]);

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        using var _ = new AssertionScope();
        ItemOf(await CartAsync(buyer), productId).IsAvailable.Should().BeTrue();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenOneCartIsChangedConcurrently_ShouldRetryBatchAndSyncAllCarts()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyers = await SeedCartsAsync(3, productId);
        var conflicted = await FirstCartInJobOrderAsync();

        // Act
        await RunAsync(productId, interceptors: [UserAddsItemTo(conflicted)]);

        // Assert
        using var _ = new AssertionScope();
        foreach (var buyer in buyers)
            ItemOf(await CartAsync(buyer), productId).IsAvailable.Should().BeFalse();
        (await CartAsync(conflicted)).Items.Should().HaveCount(2); 
        Total(nameof(ICartMetrics.RecordCartItemsSuspended)).Should().Be(3);
    }

    [Fact]
    public async Task Execute_WhenConflictHappensInFirstOfSeveralBatches_ShouldRetryOnlyThatBatchAndSyncTheRest()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyers = await SeedCartsAsync(5, productId);
        var conflicted = await FirstCartInJobOrderAsync();

        // Act
        await RunAsync(productId, batchSize: SmallBatch, interceptors: [UserAddsItemTo(conflicted)]);

        // Assert
        using var _ = new AssertionScope();
        foreach (var buyer in buyers)
            ItemOf(await CartAsync(buyer), productId).IsAvailable.Should().BeFalse();
        Total(nameof(ICartMetrics.RecordCartItemsSuspended)).Should().Be(5);
    }

    [Fact]
    public async Task Execute_WhenConflictHappensAndOnlyOneAttemptIsAllowed_ShouldThrowWithoutRetryAndMetrics()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyers = await SeedCartsAsync(3, productId);
        var conflicted = await FirstCartInJobOrderAsync();

        // Act
        var act = () => RunAsync(productId, maxAttempts: 1, interceptors: [UserAddsItemTo(conflicted)]);

        // Assert
        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        using var _ = new AssertionScope();
        foreach (var buyer in buyers.Where(b => b != conflicted))
            ItemOf(await CartAsync(buyer), productId).IsAvailable.Should().BeTrue();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenConflictHappensAndTwoAttemptsAreAllowed_ShouldSucceedOnSecondAttempt()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId, visible: false);
        var buyers = await SeedCartsAsync(2, productId);
        var conflicted = await FirstCartInJobOrderAsync();

        // Act
        var act = () => RunAsync(productId, maxAttempts: 2, interceptors: [UserAddsItemTo(conflicted)]);

        // Assert
        await act.Should().NotThrowAsync();
        foreach (var buyer in buyers)
            ItemOf(await CartAsync(buyer), productId).IsAvailable.Should().BeFalse();
    }
}