using CartService.Domain.Snapshots;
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
public class CleanupDeletedSnapshotsJobTests(SqlServerFixture db) : HandlerTestBase(db)
{
    public enum SnapshotTable { Product, Inventory, Variant }

    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);
    private static DateTimeOffset Cutoff => Now - Retention;

    private readonly FakeLogger<CleanupDeletedSnapshotsJob> _logger = new();

    private async Task RunAsync(
        int batchSize = 500, TimeSpan? batchDelay = null,
        CancellationToken ct = default, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        var options = new DeletedSnapshotsCleanupOptions
        {
            RetentionPeriod = Retention,
            BatchSize = batchSize,
            BatchDelay = batchDelay ?? TimeSpan.Zero
        };

        await new CleanupDeletedSnapshotsJob(context, _logger, Options.Create(options), Time).Execute(ct);
    }

    private async Task<Guid> SeedTombstoneAsync(SnapshotTable table, DateTimeOffset at)
    {
        var id = Guid.NewGuid();
        await using var context = Db.CreateContext();

        switch (table)
        {
            case SnapshotTable.Product:
                context.ProductSnapshots.Add(ProductSnapshot.CreateTombstone(id, at, version: 7));
                break;
            case SnapshotTable.Inventory:
                context.ProductVariantInventorySnapshots.Add(
                    ProductVariantInventorySnapshot.CreateTombstone(id, at, version: 7));
                break;
            default:
                context.ProductVariantSnapshots.Add(ProductVariantSnapshot.CreateTombstone(id, at, version: 7));
                break;
        }

        await context.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> SeedLiveOldAsync(SnapshotTable table)
    {
        var id = Guid.NewGuid();
        var old = Cutoff.AddDays(-100);
        await using var context = Db.CreateContext();

        switch (table)
        {
            case SnapshotTable.Product:
                context.ProductSnapshots.Add(
                    new ProductSnapshotBuilder().WithProductId(id).Visible(true).UpdatedAt(old).Build());
                break;
            case SnapshotTable.Inventory:
                context.ProductVariantInventorySnapshots.Add(
                    new ProductVariantInventorySnapshotBuilder().WithVariantId(id).UpdatedAt(old).Build());
                break;
            default:
                context.ProductVariantSnapshots.Add(
                    new ProductVariantSnapshotBuilder().WithVariantId(id).Build());
                break;
        }

        await context.SaveChangesAsync();
        return id;
    }

    private async Task<bool> ExistsAsync(SnapshotTable table, Guid id)
    {
        await using var context = Db.CreateContext();
        return table switch
        {
            SnapshotTable.Product => await context.ProductSnapshots.IgnoreQueryFilters()
                .AnyAsync(x => x.ProductId == id),
            SnapshotTable.Inventory => await context.ProductVariantInventorySnapshots.IgnoreQueryFilters()
                .AnyAsync(x => x.ProductVariantId == id),
            _ => await context.ProductVariantSnapshots.IgnoreQueryFilters()
                .AnyAsync(x => x.ProductVariantId == id)
        };
    }

    [Theory]
    [InlineData(SnapshotTable.Product)]
    [InlineData(SnapshotTable.Inventory)]
    [InlineData(SnapshotTable.Variant)]
    public async Task Execute_WhenTombstoneIsOlderThanRetention_ShouldDeleteIt(SnapshotTable table)
    {
        // Arrange
        var id = await SeedTombstoneAsync(table, Cutoff.AddDays(-1));

        // Act
        await RunAsync();

        // Assert
        (await ExistsAsync(table, id)).Should().BeFalse();
    }

    [Theory]
    [InlineData(SnapshotTable.Product)]
    [InlineData(SnapshotTable.Inventory)]
    [InlineData(SnapshotTable.Variant)]
    public async Task Execute_WhenTombstoneIsRecent_ShouldKeepIt(SnapshotTable table)
    {
        // Arrange
        var id = await SeedTombstoneAsync(table, Now.AddDays(-1));

        // Act
        await RunAsync();

        // Assert
        (await ExistsAsync(table, id)).Should().BeTrue();
    }

    [Theory]
    [InlineData(SnapshotTable.Product, -1, true)]
    [InlineData(SnapshotTable.Product, 0, true)] 
    [InlineData(SnapshotTable.Product, 1, false)] 
    [InlineData(SnapshotTable.Inventory, 0, true)]
    [InlineData(SnapshotTable.Inventory, 1, false)]
    [InlineData(SnapshotTable.Variant, 0, true)]
    [InlineData(SnapshotTable.Variant, 1, false)]
    public async Task Execute_ShouldTreatCutoffAsInclusive(SnapshotTable table, long ticksFromCutoff, bool deleted)
    {
        // Arrange
        var id = await SeedTombstoneAsync(table, Cutoff.AddTicks(ticksFromCutoff));

        // Act
        await RunAsync();

        // Assert
        (await ExistsAsync(table, id)).Should().Be(!deleted);
    }

    [Theory]
    [InlineData(SnapshotTable.Product)]
    [InlineData(SnapshotTable.Inventory)]
    [InlineData(SnapshotTable.Variant)]
    public async Task Execute_WhenSnapshotIsLive_ShouldNeverDeleteIt(SnapshotTable table)
    {
        // Arrange
        var id = await SeedLiveOldAsync(table);

        // Act
        await RunAsync();

        // Assert
        (await ExistsAsync(table, id)).Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WhenProductSnapshotWasDeletedRegularly_ShouldDeleteItAfterRetention()
    {
        // Arrange
        var id = Guid.NewGuid();
        await using (var seed = Db.CreateContext())
        {
            seed.ProductSnapshots.Add(new ProductSnapshotBuilder()
                .WithProductId(id).UpdatedAt(Cutoff.AddDays(-3)).Deleted().Build());
            await seed.SaveChangesAsync();
        }

        // Act
        await RunAsync();

        // Assert
        (await ExistsAsync(SnapshotTable.Product, id)).Should().BeFalse();
    }

    [Fact]
    public async Task Execute_ShouldPurgeAllThreeTablesInOneRun()
    {
        // Arrange
        var staleProduct = await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));
        var staleInventory = await SeedTombstoneAsync(SnapshotTable.Inventory, Cutoff.AddDays(-1));
        var staleVariant = await SeedTombstoneAsync(SnapshotTable.Variant, Cutoff.AddDays(-1));
        var recentProduct = await SeedTombstoneAsync(SnapshotTable.Product, Now.AddDays(-1));
        var liveVariant = await SeedLiveOldAsync(SnapshotTable.Variant);

        // Act
        await RunAsync();

        // Assert
        using var _ = new AssertionScope();
        (await ExistsAsync(SnapshotTable.Product, staleProduct)).Should().BeFalse();
        (await ExistsAsync(SnapshotTable.Inventory, staleInventory)).Should().BeFalse();
        (await ExistsAsync(SnapshotTable.Variant, staleVariant)).Should().BeFalse();
        (await ExistsAsync(SnapshotTable.Product, recentProduct)).Should().BeTrue();
        (await ExistsAsync(SnapshotTable.Variant, liveVariant)).Should().BeTrue();
    }

    [Fact]
    public async Task Execute_ShouldNotTouchCarts()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).Anonymous().CreatedAt(Cutoff.AddDays(-90)).Build());
        await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));

        // Act
        await RunAsync();

        // Assert
        (await ReadCartAsync(buyerId)).Should().NotBeNull();
    }

    [Theory]
    [InlineData(5, 2)] 
    [InlineData(4, 2)] 
    [InlineData(3, 10)]
    [InlineData(1, 1)]
    public async Task Execute_WhenExpiredRowsExceedBatchSize_ShouldDeleteAllOfThemAndKeepRecent(
        int staleCount, int batchSize)
    {
        // Arrange
        var stale = new List<Guid>();
        for (var i = 0; i < staleCount; i++)
            stale.Add(await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1 - i)));
        var recent = await SeedTombstoneAsync(SnapshotTable.Product, Now.AddDays(-1));

        // Act
        await RunAsync(batchSize);

        // Assert
        using var _ = new AssertionScope();
        foreach (var id in stale)
            (await ExistsAsync(SnapshotTable.Product, id)).Should().BeFalse();
        (await ExistsAsync(SnapshotTable.Product, recent)).Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WhenOnlyPartialBatchIsFound_ShouldNotWaitAfterIt()
    {
        // Arrange
        await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));

        // Act
        var started = System.Diagnostics.Stopwatch.StartNew();
        await RunAsync(batchSize: 500, batchDelay: TimeSpan.FromSeconds(10));
        started.Stop();

        // Assert
        started.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Execute_WhenBatchesAreFull_ShouldPauseBetweenThem()
    {
        // Arrange
        for (var i = 0; i < 3; i++)
            await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));

        // Act
        var started = System.Diagnostics.Stopwatch.StartNew();
        await RunAsync(batchSize: 2, batchDelay: TimeSpan.FromMilliseconds(300));
        started.Stop();

        // Assert
        started.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task Execute_WhenNothingToDelete_ShouldNotLog()
    {
        // Arrange
        await SeedTombstoneAsync(SnapshotTable.Product, Now.AddDays(-1));

        // Act
        await RunAsync();

        // Assert
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Execute_ShouldLogPerTableOnlyForTablesWithDeletionsAndTotalOnce()
    {
        // Arrange
        for (var i = 0; i < 2; i++)
            await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));
        await SeedTombstoneAsync(SnapshotTable.Variant, Cutoff.AddDays(-1));

        // Act
        await RunAsync();

        // Assert
        var records = _logger.Collector.GetSnapshot();
        using var _ = new AssertionScope();
        records.Should().HaveCount(3);
        records.Should().OnlyContain(r => r.Level == LogLevel.Information);
        records.Should().ContainSingle(r => r.Message.Contains("ProductSnapshot") && r.Message.Contains("Deleted 2"));
        records.Should().ContainSingle(r => r.Message.Contains("ProductVariantSnapshot") && r.Message.Contains("Deleted 1"));
        records.Should().ContainSingle(r => r.Message.Contains("Total deleted: 3") && r.Message.Contains("Tables processed: 3"));
        records.Should().NotContain(r => r.Message.Contains("ProductVariantInventorySnapshot"));
    }

    [Fact]
    public async Task Execute_WhenRunTwice_ShouldLogOnlyFirstRun()
    {
        // Arrange
        await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));

        // Act
        await RunAsync();
        var afterFirst = _logger.Collector.GetSnapshot().Count;
        await RunAsync();

        // Assert
        _logger.Collector.GetSnapshot().Should().HaveCount(afterFirst);
    }

    [Fact]
    public async Task Execute_WhenAllTablesFail_ShouldLogErrorPerTableAndThrowAggregateWithAllFailures()
    {
        // Arrange
        await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));
        await SeedTombstoneAsync(SnapshotTable.Inventory, Cutoff.AddDays(-1));
        await SeedTombstoneAsync(SnapshotTable.Variant, Cutoff.AddDays(-1));

        // Act
        var act = () => RunAsync(interceptors: new ThrowOnDeleteFromTableInterceptor("Snapshots"));

        // Assert
        var ex = await act.Should().ThrowAsync<AggregateException>();
        var records = _logger.Collector.GetSnapshot();
        using var _ = new AssertionScope();
        ex.Which.InnerExceptions.Should().HaveCount(3);
        records.Count(r => r.Level == LogLevel.Error).Should().Be(3);
        records.Should().NotContain(r => r.Level == LogLevel.Information);
    }

    [Fact]
    public async Task Execute_WhenOneTableFails_ShouldPurgeOthersLogErrorAndThrowAggregate()
    {
        // Arrange
        var product = await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));
        var inventory = await SeedTombstoneAsync(SnapshotTable.Inventory, Cutoff.AddDays(-1));
        var variant = await SeedTombstoneAsync(SnapshotTable.Variant, Cutoff.AddDays(-1));

        // Act
        var act = () => RunAsync(interceptors: new ThrowOnDeleteFromTableInterceptor("[ProductSnapshots]"));

        // Assert
        var ex = await act.Should().ThrowAsync<AggregateException>();
        ex.Which.InnerExceptions.Should().ContainSingle().Which.Should().BeOfType<InvalidOperationException>();

        var records = _logger.Collector.GetSnapshot();
        using var _ = new AssertionScope();
        (await ExistsAsync(SnapshotTable.Product, product)).Should().BeTrue();
        (await ExistsAsync(SnapshotTable.Inventory, inventory)).Should().BeFalse();
        (await ExistsAsync(SnapshotTable.Variant, variant)).Should().BeFalse();
        records.Should().ContainSingle(r => r.Level == LogLevel.Error && r.Message.Contains("ProductSnapshot"));
        records.Should().ContainSingle(r => r.Message.Contains("Total deleted: 2") && r.Message.Contains("Tables processed: 2"));
    }

    [Fact]
    public async Task Execute_WhenTokenIsAlreadyCancelled_ShouldThrowWithoutLoggingErrorOrDeleting()
    {
        // Arrange
        var id = await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act
        var act = () => RunAsync(ct: cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        using var _ = new AssertionScope();
        (await ExistsAsync(SnapshotTable.Product, id)).Should().BeTrue();
        _logger.Collector.GetSnapshot().Should().NotContain(r => r.Level == LogLevel.Error);
    }

    [Fact]
    public async Task Execute_WhenCancelledBetweenBatches_ShouldStopAndSkipRemainingTables()
    {
        // Arrange
        for (var i = 0; i < 4; i++)
            await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));
        var inventory = await SeedTombstoneAsync(SnapshotTable.Inventory, Cutoff.AddDays(-1));

        using var cts = new CancellationTokenSource();
        var interceptor = new DeleteCommandInterceptor(afterEach: () => cts.Cancel());

        // Act
        var act = () => RunAsync(batchSize: 2, ct: cts.Token, interceptors: interceptor);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        using var _ = new AssertionScope();
        (await ExistsAsync(SnapshotTable.Inventory, inventory)).Should().BeTrue();
        _logger.Collector.GetSnapshot().Should().NotContain(r => r.Level == LogLevel.Error);
    }

    [Fact]
    public async Task Execute_WhenTableFailsOnSecondBatch_ShouldKeepAndLogProgressOfFirstBatch()
    {
        // Arrange
        var ids = new List<Guid>();
        for (var i = 0; i < 4; i++)
            ids.Add(await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1 - i)));

        // Act
        var act = () => RunAsync(batchSize: 2, interceptors: new ThrowOnNthDeleteInterceptor(2));

        // Assert
        await act.Should().ThrowAsync<AggregateException>();
        var remaining = 0;
        foreach (var id in ids)
            remaining += await ExistsAsync(SnapshotTable.Product, id) ? 1 : 0;

        var records = _logger.Collector.GetSnapshot();
        using var _ = new AssertionScope();
        remaining.Should().Be(2);
        records.Should().ContainSingle(r => r.Level == LogLevel.Error && r.Message.Contains("after deleting 2"));
        records.Should().ContainSingle(r => r.Message.Contains("Total deleted: 2"));
    }

    [Fact]
    public async Task Execute_WhenCancelledAfterSomeDeletions_ShouldLogWarningWithProgressAndNoError()
    {
        // Arrange
        for (var i = 0; i < 4; i++)
            await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));

        using var cts = new CancellationTokenSource();
        var interceptor = new DeleteCommandInterceptor(afterEach: () => cts.Cancel());

        // Act
        var act = () => RunAsync(batchSize: 2, ct: cts.Token, interceptors: interceptor);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        var records = _logger.Collector.GetSnapshot();
        using var _ = new AssertionScope();
        records.Should().ContainSingle(r => r.Level == LogLevel.Warning && r.Message.Contains("after deleting 2"));
        records.Should().NotContain(r => r.Level == LogLevel.Error);
    }

    [Fact]
    public async Task Execute_WhenNothingFails_ShouldNotThrow()
    {
        // Arrange
        await SeedTombstoneAsync(SnapshotTable.Product, Cutoff.AddDays(-1));

        // Act
        var act = () => RunAsync();

        // Assert
        await act.Should().NotThrowAsync();
    }
}