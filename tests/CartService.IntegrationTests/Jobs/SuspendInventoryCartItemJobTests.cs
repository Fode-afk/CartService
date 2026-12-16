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
public class SuspendInventoryCartItemJobTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private const int SmallBatch = 2;

    private readonly ICartMetrics _metrics = Substitute.For<ICartMetrics>();

    private async Task RunAsync(
        Guid variantId,
        RecordingDomainEventsDispatcher? dispatcher = null,
        CancellationToken ct = default,
        int batchSize = 100,
        int maxAttempts = 3,
        IInterceptor[]? interceptors = null)
    {
        await using var context = dispatcher is null
            ? Db.CreateContext(interceptors ?? [])
            : Db.CreateContext(dispatcher, interceptors ?? []);

        var options = new SuspendInventoryCartItemOptions
        {
            BatchSize = batchSize,
            MaxConcurrencyAttempts = maxAttempts
        };

        await new SuspendInventoryCartItemJob(context, _metrics, Options.Create(options), Time)
            .Execute(variantId, ct);
    }

    private async Task SeedInventoryAsync(Guid variantId, int quantity, long version = 5)
    {
        await using var context = Db.CreateContext();
        context.ProductVariantInventorySnapshots.Add(new ProductVariantInventorySnapshotBuilder()
            .WithVariantId(variantId).WithQuantity(quantity).WithVersion(version).Build());
        await context.SaveChangesAsync();
    }

    private async Task SeedDeletedInventoryAsync(Guid variantId, bool tombstone)
    {
        await using var context = Db.CreateContext();
        context.ProductVariantInventorySnapshots.Add(tombstone
            ? ProductVariantInventorySnapshot.CreateTombstone(variantId, Now.AddMinutes(-5), version: 7)
            : new ProductVariantInventorySnapshotBuilder()
                .WithVariantId(variantId).WithQuantity(10).Deleted().Build());
        await context.SaveChangesAsync();
    }

    private async Task<List<Guid>> SeedCartsAsync(
        int count, Guid variantId, SuspensionReason? suspendedWith = null,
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
                ? builder.WithSuspendedItem(Guid.NewGuid(), reason, 1, variantId)
                : builder.WithItem(Guid.NewGuid(), 1, variantId);

            context.Carts.Add(builder.Build());
        }

        await context.SaveChangesAsync();
        return buyers;
    }

    private async Task<Cart> CartAsync(Guid buyerId) => (await ReadCartAsync(buyerId))!;

    private static CartItem ItemOf(Cart cart, Guid variantId) => cart.Items.Single(i => i.VariantId == variantId);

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
    public async Task Execute_WhenVariantIsOutOfStock_ShouldSuspendItemWithOutOfStockReason()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyer = (await SeedCartsAsync(1, variantId)).Single();
        var before = await CartAsync(buyer);

        // Act
        await RunAsync(variantId);

        // Assert
        var cart = await CartAsync(buyer);
        var item = ItemOf(cart, variantId);
        using var _ = new AssertionScope();
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.UpdatedAt.Should().Be(Now);
        item.Quantity.Should().Be(ItemOf(before, variantId).Quantity);
        cart.Version.Should().Be(before.Version + 1);
        cart.UpdatedAt.Should().Be(Now);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Execute_WhenInventoryIsDeleted_ShouldSuspendItems(bool tombstone)
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedDeletedInventoryAsync(variantId, tombstone);
        var buyer = (await SeedCartsAsync(1, variantId)).Single();

        // Act
        await RunAsync(variantId);

        // Assert
        var item = ItemOf(await CartAsync(buyer), variantId);
        using var _ = new AssertionScope();
        item.IsAvailable.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
    }

    [Fact]
    public async Task Execute_WhenSuspending_ShouldKeepOtherReasonsOfItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyer = (await SeedCartsAsync(1, variantId, SuspensionReason.Unpublished)).Single();

        // Act
        await RunAsync(variantId);

        // Assert
        ItemOf(await CartAsync(buyer), variantId).SuspensionReasons.Should()
            .BeEquivalentTo([SuspensionReason.Unpublished, SuspensionReason.OutOfStock]);
    }

    [Fact]
    public async Task Execute_WhenItemIsAlreadySuspendedAsOutOfStock_ShouldNotChangeCart()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyer = (await SeedCartsAsync(1, variantId, SuspensionReason.OutOfStock)).Single();
        var before = await CartAsync(buyer);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await RunAsync(variantId, dispatcher);

        // Assert
        using var _ = new AssertionScope();
        (await CartAsync(buyer)).Version.Should().Be(before.Version);
        dispatcher.Calls.Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenVariantIsBackInStock_ShouldRestoreOutOfStockItem()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 5);
        var buyer = (await SeedCartsAsync(1, variantId, SuspensionReason.OutOfStock)).Single();

        // Act
        await RunAsync(variantId);

        // Assert
        var item = ItemOf(await CartAsync(buyer), variantId);
        using var _ = new AssertionScope();
        item.IsAvailable.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenVariantIsInStockAndItemHasAnotherReason_ShouldNotRestoreIt()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 5);
        var buyer = (await SeedCartsAsync(1, variantId, SuspensionReason.Unpublished)).Single();
        var before = await CartAsync(buyer);

        // Act
        await RunAsync(variantId);

        // Assert
        var cart = await CartAsync(buyer);
        using var _ = new AssertionScope();
        ItemOf(cart, variantId).SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.Unpublished);
        cart.Version.Should().Be(before.Version);
    }

    [Fact]
    public async Task Execute_WhenVariantIsInStockAndItemHasTwoReasons_ShouldRemoveOnlyOutOfStock()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 5);
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId)
            .WithSuspendedItem(Guid.NewGuid(), [SuspensionReason.OutOfStock, SuspensionReason.Unpublished], 1, variantId)
            .Build());

        // Act
        await RunAsync(variantId);

        // Assert
        var item = ItemOf(await CartAsync(buyerId), variantId);
        using var _ = new AssertionScope();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.Unpublished);
        item.IsAvailable.Should().BeFalse();
        Total(nameof(ICartMetrics.RecordCartItemsRestored)).Should().Be(1);
    }

    [Fact]
    public async Task Execute_WhenVariantIsInStockAndItemIsAvailable_ShouldDoNothing()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 5);
        var buyer = (await SeedCartsAsync(2, variantId)).First();
        var before = await CartAsync(buyer);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await RunAsync(variantId, dispatcher);

        // Assert
        using var _ = new AssertionScope();
        (await CartAsync(buyer)).Version.Should().Be(before.Version);
        dispatcher.Calls.Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenQuantityInCartExceedsStockButStockIsPositive_ShouldNotSuspend()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 1);
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid(), 5, variantId).Build());

        // Act
        await RunAsync(variantId);

        // Assert
        ItemOf(await CartAsync(buyerId), variantId).IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WhenStockRunsOutAndComesBack_ShouldReturnItemToAvailableState()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0, version: 5);
        var buyer = (await SeedCartsAsync(1, variantId)).Single();

        // Act
        await RunAsync(variantId);
        await using (var context = Db.CreateContext())
        {
            var snapshot = await context.ProductVariantInventorySnapshots
                .SingleAsync(s => s.ProductVariantId == variantId);
            snapshot.TryApply(Qty.Of(3), Now, snapshot.Version + 1);
            await context.SaveChangesAsync();
        }
        await RunAsync(variantId);

        // Assert
        ItemOf(await CartAsync(buyer), variantId).IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_ShouldTouchOnlyItemsOfRequestedVariant()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var siblingId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        await SeedInventoryAsync(siblingId, 0);
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId)
            .WithItem(productId, 1, variantId).WithItem(productId, 3, siblingId).Build());

        // Act
        await RunAsync(variantId);

        // Assert
        var cart = await CartAsync(buyerId);
        using var _ = new AssertionScope();
        ItemOf(cart, variantId).IsAvailable.Should().BeFalse();
        ItemOf(cart, siblingId).IsAvailable.Should().BeTrue();
        ItemOf(cart, siblingId).Quantity.Should().Be(Qty.Of(3));
    }

    [Fact]
    public async Task Execute_ShouldNotTouchCartsWithoutThisVariant()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var strangerId = Guid.NewGuid();
        var stranger = new CartBuilder().WithBuyerId(strangerId).WithItem(Guid.NewGuid()).Build();
        await SeedCartAsync(stranger);

        // Act
        await RunAsync(variantId);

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
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var inDe = (await SeedCartsAsync(1, variantId, market: Market.DE)).Single();
        var inBy = (await SeedCartsAsync(1, variantId, market: Market.BY)).Single();
        var anonymous = (await SeedCartsAsync(1, variantId, anonymous: true)).Single();

        // Act
        await RunAsync(variantId);

        // Assert
        using var _ = new AssertionScope();
        foreach (var buyer in new[] { inDe, inBy, anonymous })
            ItemOf(await CartAsync(buyer), variantId).IsAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task Execute_WhenSnapshotDoesNotExist_ShouldDoNothingAndNotThrow()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var buyer = (await SeedCartsAsync(1, variantId)).Single();
        var before = await CartAsync(buyer);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        var act = () => RunAsync(variantId, dispatcher);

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
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyer = (await SeedCartsAsync(1, variantId)).Single();
        var before = await CartAsync(buyer);

        // Act
        await RunAsync(variantId);
        Time.Advance(TimeSpan.FromMinutes(1));
        await RunAsync(variantId);

        // Assert
        var cart = await CartAsync(buyer);
        using var _ = new AssertionScope();
        cart.Version.Should().Be(before.Version + 1);
        cart.UpdatedAt.Should().Be(Now);
        Total(nameof(ICartMetrics.RecordCartItemsSuspended)).Should().Be(1);
    }

    [Fact]
    public async Task Execute_WhenItemsSuspended_ShouldDispatchItemSuspendedEventPerCartPostCommit()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyers = await SeedCartsAsync(3, variantId);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await RunAsync(variantId, dispatcher);

        // Assert
        var events = dispatcher.PostBatches.Single();
        using var _ = new AssertionScope();
        events.Should().OnlyContain(e => e is CartItemSuspendedDomainEvent);
        events.Cast<CartItemSuspendedDomainEvent>().Select(e => e.BuyerId).Should().BeEquivalentTo(buyers);
    }

    [Fact]
    public async Task Execute_WhenItemsRestored_ShouldDispatchItemRestoredEvent()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 5);
        var buyer = (await SeedCartsAsync(1, variantId, SuspensionReason.OutOfStock)).Single();
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await RunAsync(variantId, dispatcher);

        // Assert
        dispatcher.PostBatches.Single().Should().ContainSingle()
            .Which.Should().BeOfType<CartItemRestoredDomainEvent>().Which.BuyerId.Should().Be(buyer);
    }

    [Fact]
    public async Task Execute_WhenSuspending_ShouldRecordSuspendedMetricWithReasonAndNoRestored()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        await SeedCartsAsync(2, variantId);

        // Act
        await RunAsync(variantId);

        // Assert
        using var _ = new AssertionScope();
        _metrics.Received(1).RecordCartItemsSuspended(2, "OutOfStock");
        _metrics.DidNotReceive().RecordCartItemsRestored(Arg.Any<int>());
    }

    [Fact]
    public async Task Execute_WhenRestoring_ShouldRecordRestoredMetricAndNoSuspended()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 5);
        await SeedCartsAsync(2, variantId, SuspensionReason.OutOfStock);

        // Act
        await RunAsync(variantId);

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
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyers = await SeedCartsAsync(count, variantId);

        // Act
        await RunAsync(variantId, batchSize: SmallBatch);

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
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        await SeedCartsAsync(5, variantId);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await RunAsync(variantId, dispatcher, batchSize: SmallBatch);

        // Assert
        dispatcher.PostBatches.Select(b => b.Count).Should().Equal(2, 2, 1);
    }

    [Fact]
    public async Task Execute_WhenSomeCartsNeedNoChangeAcrossBatches_ShouldStillReachAllOthers()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        await SeedCartsAsync(4, variantId, SuspensionReason.OutOfStock);
        await SeedCartsAsync(4, variantId);

        // Act
        await RunAsync(variantId, batchSize: SmallBatch);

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
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyer = (await SeedCartsAsync(1, variantId)).Single();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act
        var act = () => RunAsync(variantId, ct: cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        ItemOf(await CartAsync(buyer), variantId).IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WhenSaveFails_ShouldPropagateAndNotRecordMetrics()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyer = (await SeedCartsAsync(1, variantId)).Single();

        // Act
        var act = () => RunAsync(variantId, interceptors: [new ThrowOnSaveInterceptor()]);

        await act.Should().ThrowAsync<DbUpdateException>();
        using var _ = new AssertionScope();
        ItemOf(await CartAsync(buyer), variantId).IsAvailable.Should().BeTrue();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenOneCartIsChangedConcurrently_ShouldRetryBatchAndSyncAllCarts()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyers = await SeedCartsAsync(3, variantId);
        var conflicted = await FirstCartInJobOrderAsync();

        // Act
        await RunAsync(variantId, interceptors: [UserAddsItemTo(conflicted)]);

        // Assert
        using var _ = new AssertionScope();
        foreach (var buyer in buyers)
            ItemOf(await CartAsync(buyer), variantId).IsAvailable.Should().BeFalse();
        (await CartAsync(conflicted)).Items.Should().HaveCount(2); 
        Total(nameof(ICartMetrics.RecordCartItemsSuspended)).Should().Be(3);
    }

    [Fact]
    public async Task Execute_WhenConflictHappensInFirstOfSeveralBatches_ShouldRetryOnlyThatBatchAndSyncTheRest()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyers = await SeedCartsAsync(5, variantId);
        var conflicted = await FirstCartInJobOrderAsync();

        // Act
        await RunAsync(variantId, batchSize: SmallBatch, interceptors: [UserAddsItemTo(conflicted)]);

        // Assert
        using var _ = new AssertionScope();
        foreach (var buyer in buyers)
            ItemOf(await CartAsync(buyer), variantId).IsAvailable.Should().BeFalse();
        Total(nameof(ICartMetrics.RecordCartItemsSuspended)).Should().Be(5);
    }

    [Fact]
    public async Task Execute_WhenConflictHappensAndOnlyOneAttemptIsAllowed_ShouldThrowWithoutRetryAndMetrics()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyers = await SeedCartsAsync(3, variantId);
        var conflicted = await FirstCartInJobOrderAsync();

        // Act
        var act = () => RunAsync(variantId, maxAttempts: 1, interceptors: [UserAddsItemTo(conflicted)]);

        // Assert
        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        using var _ = new AssertionScope();
        foreach (var buyer in buyers.Where(b => b != conflicted))
            ItemOf(await CartAsync(buyer), variantId).IsAvailable.Should().BeTrue();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenConflictHappensAndTwoAttemptsAreAllowed_ShouldSucceedOnSecondAttempt()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        await SeedInventoryAsync(variantId, 0);
        var buyers = await SeedCartsAsync(2, variantId);
        var conflicted = await FirstCartInJobOrderAsync();

        // Act
        var act = () => RunAsync(variantId, maxAttempts: 2, interceptors: [UserAddsItemTo(conflicted)]);

        // Assert
        await act.Should().NotThrowAsync();
        foreach (var buyer in buyers)
            ItemOf(await CartAsync(buyer), variantId).IsAvailable.Should().BeFalse();
    }
}