using CartService.Infrastructure.Jobs;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Jobs;

[Collection(DatabaseCollection.Name)]
public class CleanupAnonymousCartsJobTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);
    private static DateTimeOffset Cutoff => Now - Retention;

    private readonly FakeLogger<CleanupAnonymousCartsJob> _logger = new();

    private async Task RunAsync(
        int batchSize = 500, CancellationToken ct = default, IInterceptor[]? interceptors = null,
        TimeSpan? batchDelay = null)
    {
        await using var context = Db.CreateContext(interceptors ?? []);
        var options = new AnonymousCartsCleanupOptions
        {
            RetentionPeriod = Retention,
            BatchSize = batchSize,
            BatchDelay = batchDelay ?? TimeSpan.Zero
        };

        await new CleanupAnonymousCartsJob(context, _logger, Options.Create(options), Time).Execute(ct);
    }

    private async Task<Guid> SeedCartAtAsync(
        DateTimeOffset createdAt, DateTimeOffset? updatedAt = null, bool anonymous = true)
    {
        var buyerId = Guid.NewGuid();
        var builder = new CartBuilder().WithBuyerId(buyerId).CreatedAt(createdAt).WithoutDomainEvents();
        if (anonymous)
            builder.Anonymous();

        var cart = builder.Build();

        if (updatedAt is { } at)
            cart.AddItem(Guid.NewGuid(), Guid.NewGuid(), [cart.Market], Guid.NewGuid(), Qty.Of(1), Qty.Of(10), at);

        await SeedCartAsync(cart);
        return buyerId;
    }

    private async Task<HashSet<Guid>> RemainingBuyersAsync()
    {
        await using var context = Db.CreateContext();
        return (await context.Carts.Select(c => c.BuyerId).ToListAsync()).ToHashSet();
    }

    [Fact]
    public async Task Execute_WhenAnonymousCartWithoutItemsIsOlderThanRetention_ShouldDeleteIt()
    {
        // Arrange
        var old = await SeedCartAtAsync(Cutoff.AddDays(-1));

        // Act
        await RunAsync();

        // Assert
        (await RemainingBuyersAsync()).Should().NotContain(old);
    }

    [Fact]
    public async Task Execute_WhenAnonymousCartIsRecent_ShouldKeepIt()
    {
        // Arrange
        var recent = await SeedCartAtAsync(Now.AddDays(-1));

        // Act
        await RunAsync();

        // Assert
        (await RemainingBuyersAsync()).Should().Contain(recent);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task Execute_ShouldTreatCutoffAsInclusive(long ticksFromCutoff, bool deleted)
    {
        // Arrange
        var buyer = await SeedCartAtAsync(Cutoff.AddTicks(ticksFromCutoff));

        // Act
        await RunAsync();

        // Assert
        (await RemainingBuyersAsync()).Contains(buyer).Should().Be(!deleted);
    }

    [Fact]
    public async Task Execute_WhenCartIsRegistered_ShouldNeverDeleteIt()
    {
        // Arrange
        var registered = await SeedCartAtAsync(Cutoff.AddYears(-1), anonymous: false);

        // Act
        await RunAsync();

        // Assert
        (await RemainingBuyersAsync()).Should().Contain(registered);
    }

    [Fact]
    public async Task Execute_WhenCartWasCreatedLongAgoButUpdatedRecently_ShouldKeepIt()
    {
        // Arrange
        var active = await SeedCartAtAsync(Cutoff.AddDays(-100), updatedAt: Now.AddDays(-1));

        // Act
        await RunAsync();

        // Assert
        (await RemainingBuyersAsync()).Should().Contain(active);
    }

    [Fact]
    public async Task Execute_WhenCartWasLastUpdatedBeforeCutoff_ShouldDeleteIt()
    {
        // Arrange
        var abandoned = await SeedCartAtAsync(Cutoff.AddDays(-100), updatedAt: Cutoff.AddDays(-2));

        // Act
        await RunAsync();

        // Assert
        (await RemainingBuyersAsync()).Should().NotContain(abandoned);
    }

    [Fact]
    public async Task Execute_WithMixedCarts_ShouldDeleteOnlyStaleAnonymousOnes()
    {
        // Arrange
        var staleA = await SeedCartAtAsync(Cutoff.AddDays(-5));
        var staleB = await SeedCartAtAsync(Cutoff.AddDays(-50), updatedAt: Cutoff.AddDays(-3));
        var recent = await SeedCartAtAsync(Now.AddDays(-2));
        var revived = await SeedCartAtAsync(Cutoff.AddDays(-50), updatedAt: Now.AddDays(-1));
        var registered = await SeedCartAtAsync(Cutoff.AddDays(-50), anonymous: false);

        // Act
        await RunAsync();

        // Assert
        (await RemainingBuyersAsync()).Should().BeEquivalentTo([recent, revived, registered]);
    }

    [Fact]
    public async Task Execute_ShouldDeleteItemsOfDeletedCartsAndKeepOthers()
    {
        // Arrange
        var stale = await SeedCartAtAsync(Cutoff.AddDays(-5), updatedAt: Cutoff.AddDays(-5));
        var kept = await SeedCartAtAsync(Now.AddDays(-1), updatedAt: Now.AddDays(-1));
        (await CountCartItemsAsync()).Should().Be(2);

        // Act
        await RunAsync();

        // Assert
        using var _ = new AssertionScope();
        (await CountCartItemsAsync()).Should().Be(1);
        (await ReadCartAsync(kept))!.Items.Should().ContainSingle();
        (await ReadCartAsync(stale)).Should().BeNull();
    }

    [Theory]
    [InlineData(5, 2)] 
    [InlineData(4, 2)] 
    [InlineData(3, 10)]
    [InlineData(1, 1)]
    public async Task Execute_WhenStaleCartsExceedBatchSize_ShouldDeleteAllOfThemAndKeepRecent(
        int staleCount, int batchSize)
    {
        // Arrange
        for (var i = 0; i < staleCount; i++)
            await SeedCartAtAsync(Cutoff.AddDays(-1 - i));
        var recent = await SeedCartAtAsync(Now.AddDays(-1));

        // Act
        await RunAsync(batchSize);

        // Assert
        (await RemainingBuyersAsync()).Should().BeEquivalentTo([recent]);
    }

    [Fact]
    public async Task Execute_WhenNothingToDelete_ShouldDoNothing()
    {
        // Arrange
        var recent = await SeedCartAtAsync(Now.AddDays(-1));

        // Act
        await RunAsync();

        // Assert
        using var _ = new AssertionScope();
        (await RemainingBuyersAsync()).Should().BeEquivalentTo([recent]);
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenDatabaseIsEmpty_ShouldCompleteWithoutErrorOrLog()
    {
        // Act
        var act = () => RunAsync();

        // Assert
        await act.Should().NotThrowAsync();
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_WhenCartsAreDeletedInSeveralBatches_ShouldLogTotalCountOnce()
    {
        // Arrange
        for (var i = 0; i < 5; i++)
            await SeedCartAtAsync(Cutoff.AddDays(-1));

        // Act
        await RunAsync(batchSize: 2);

        // Assert
        var record = _logger.Collector.GetSnapshot().Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        record.Level.Should().Be(LogLevel.Information);
        record.Message.Should().Contain("removed 5 carts");
    }

    [Fact]
    public async Task Execute_WhenRunTwice_ShouldLogOnlyFirstRun()
    {
        // Arrange
        await SeedCartAtAsync(Cutoff.AddDays(-1));

        // Act
        await RunAsync();
        await RunAsync();

        // Assert
        _logger.Collector.GetSnapshot().Should().ContainSingle();
    }

    [Fact]
    public async Task Execute_WhenTokenIsAlreadyCancelled_ShouldThrowAndDeleteNothing()
    {
        // Arrange
        var stale = await SeedCartAtAsync(Cutoff.AddDays(-1));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act
        var act = () => RunAsync(ct: cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        (await RemainingBuyersAsync()).Should().Contain(stale);
    }

    [Fact]
    public async Task Execute_WhenCancelledBetweenBatches_ShouldStopAndKeepRemainingCarts()
    {
        // Arrange
        for (var i = 0; i < 5; i++)
            await SeedCartAtAsync(Cutoff.AddDays(-1));

        using var cts = new CancellationTokenSource();
        var interceptor = new DeleteCommandInterceptor(afterEach: () => cts.Cancel());

        // Act
        var act = () => RunAsync(batchSize: 2, cts.Token, [interceptor]);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        (await CountCartsAsync()).Should().Be(3);
    }

    [Fact]
    public async Task Execute_WhenCartBecomesActiveAfterSelection_ShouldNotDeleteIt()
    {
        // Arrange
        var stale = await SeedCartAtAsync(Cutoff.AddDays(-1));
        var revived = await SeedCartAtAsync(Cutoff.AddDays(-1));

        var userAction = new DeleteCommandInterceptor(beforeFirst: async () =>
        {
            await using var other = Db.CreateContext();
            var cart = await other.Carts.Include(c => c.Items).SingleAsync(c => c.BuyerId == revived);
            cart.AddItem(Guid.NewGuid(), Guid.NewGuid(), [cart.Market], Guid.NewGuid(), Qty.Of(1), Qty.Of(10), Now);
            await other.SaveChangesAsync();
        });

        // Act
        await RunAsync(interceptors: [userAction]);

        // Assert
        using var _ = new AssertionScope();
        (await RemainingBuyersAsync()).Should().BeEquivalentTo([revived]);
        (await ReadCartAsync(revived))!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Execute_WhenCartBecomesRegisteredAfterSelection_ShouldNotDeleteIt()
    {
        // Arrange
        var buyer = await SeedCartAtAsync(Cutoff.AddDays(-1));

        var registration = new DeleteCommandInterceptor(beforeFirst: async () =>
        {
            await using var other = Db.CreateContext();
            var cart = await other.Carts.SingleAsync(c => c.BuyerId == buyer);
            cart.MarkAsRegistered(Now);
            await other.SaveChangesAsync();
        });

        // Act
        await RunAsync(interceptors: [registration]);

        // Assert
        (await ReadCartAsync(buyer))!.IsAnonymous.Should().BeFalse();
    }

    [Fact]
    public async Task Execute_WhenCancelledBetweenBatches_ShouldStillLogProgressOfDeletedCarts()
    {
        // Arrange
        for (var i = 0; i < 5; i++)
            await SeedCartAtAsync(Cutoff.AddDays(-1));

        using var cts = new CancellationTokenSource();
        var interceptor = new DeleteCommandInterceptor(afterEach: () => cts.Cancel());

        // Act
        var act = () => RunAsync(batchSize: 2, cts.Token, [interceptor]);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        var record = _logger.Collector.GetSnapshot().Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        record.Level.Should().Be(LogLevel.Information);
        record.Message.Should().Contain("removed 2 carts");
    }

    [Fact]
    public async Task Execute_WhenCancelledBeforeAnythingIsDeleted_ShouldNotLog()
    {
        var stale = await SeedCartAtAsync(Cutoff.AddDays(-1));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = () => RunAsync(ct: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        using var _ = new AssertionScope();
        _logger.Collector.GetSnapshot().Should().BeEmpty();
        (await RemainingBuyersAsync()).Should().Contain(stale);
    }

    [Fact]
    public async Task Execute_WhenSomeCartsBecomeActiveBetweenSelectionAndDelete_ShouldStillDeleteAllOthers()
    {
        // Arrange
        var staleIds = new List<Guid>();
        for (var i = 0; i < 3; i++)
            staleIds.Add(await SeedCartAtAsync(Cutoff.AddDays(-1)));

        await using var probe = Db.CreateContext();
        var revivedId = (await probe.Carts.OrderBy(c => c.Id).Select(c => c.BuyerId).FirstAsync());

        var userAction = new DeleteCommandInterceptor(beforeFirst: async () =>
        {
            await using var other = Db.CreateContext();
            var cart = await other.Carts.Include(c => c.Items).SingleAsync(c => c.BuyerId == revivedId);
            cart.AddItem(Guid.NewGuid(), Guid.NewGuid(), [cart.Market], Guid.NewGuid(), Qty.Of(1), Qty.Of(10), Now);
            await other.SaveChangesAsync();
        });

        // Act
        await RunAsync(batchSize: 2, interceptors: [userAction]);

        // Assert
        (await RemainingBuyersAsync()).Should().BeEquivalentTo([revivedId]);
    }

    [Fact]
    public async Task Execute_WhenBatchesAreFull_ShouldPauseBetweenThem()
    {
        // Arrange
        for (var i = 0; i < 3; i++)
            await SeedCartAtAsync(Cutoff.AddDays(-1));

        // Act
        var started = System.Diagnostics.Stopwatch.StartNew();
        await RunAsync(batchSize: 2, batchDelay: TimeSpan.FromMilliseconds(300));
        started.Stop();

        // Assert
        started.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task Execute_WhenOnlyPartialBatchIsFound_ShouldNotWaitAfterIt()
    {
        // Arrange
        await SeedCartAtAsync(Cutoff.AddDays(-1));

        // Act
        var started = System.Diagnostics.Stopwatch.StartNew();
        await RunAsync(batchSize: 500, batchDelay: TimeSpan.FromSeconds(10));
        started.Stop();

        // Assert
        started.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }
}