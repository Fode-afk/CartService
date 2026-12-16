using CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot;
using CartService.Application.Interfaces.Metrics;
using CartService.Application.Messaging;
using CartService.Domain.Exceptions;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using migApp.Shared.Domain.ValueObjects;
using NSubstitute;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.IntegrationEventHandlers.ProductSnapshot;

[Collection(DatabaseCollection.Name)]
public class UpdateProductSnapshotMarketsCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private readonly IPublishEndpoint _publish = Substitute.For<IPublishEndpoint>();
    private readonly ICartMetrics _metrics = Substitute.For<ICartMetrics>();
    private readonly FakeLogger<UpdateProductSnapshotMarketsCommandHandler> _logger = new();

    private async Task HandleAsync(UpdateProductSnapshotMarketsCommand command, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        await new UpdateProductSnapshotMarketsCommandHandler(context, _publish, _metrics, _logger, Time)
            .Handle(command, CancellationToken.None);
    }

    private static UpdateProductSnapshotMarketsCommand Command(Guid productId, long version, params string[] markets) =>
        new(productId, markets, version);

    private async Task SeedSnapshotAsync(Domain.Snapshots.ProductSnapshot snapshot)
    {
        await using var context = Db.CreateContext();
        context.ProductSnapshots.Add(snapshot);
        await context.SaveChangesAsync();
    }

    private async Task<Domain.Snapshots.ProductSnapshot> ReadAsync(Guid productId)
    {
        await using var context = Db.CreateContext();
        return await context.ProductSnapshots.IgnoreQueryFilters()
            .AsNoTracking().SingleAsync(p => p.ProductId == productId);
    }

    private async Task<Guid> SeedLiveAsync(long version = 5, bool visible = true, params Market[] markets)
    {
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).Visible(visible).WithVersion(version).WithMarkets(markets).Build());
        return productId;
    }

    private async Task<long> VersionOf(Guid productId) => (await ReadAsync(productId)).Version;

    private void AssertSyncRequestedFor(Guid productId) =>
        _publish.Received(1).Publish(
            Arg.Is<SyncCartItemsMarketRequested>(m => m.ProductId == productId),
            Arg.Any<CancellationToken>());

    [Fact]
    public async Task Handle_WhenVersionIsNewer_ShouldReplaceMarketsAndApplyVersionAndTime()
    {
        // Arrange
        var vendorId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).WithVendorId(vendorId).Visible(true).WithMarkets(Market.DE).Build());
        var version = await VersionOf(productId);

        // Act
        await HandleAsync(Command(productId, version + 1, "BY", "FR"));

        // Assert
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.Markets.Should().Equal(Market.BY, Market.FR);
        snapshot.Version.Should().Be(version + 1);
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.IsVisiblePublicly.Should().BeTrue();
        snapshot.VendorId.Should().Be(vendorId);
        snapshot.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_WhenMarketsAreEmpty_ShouldClearMarkets()
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE, Market.BY]);

        // Act
        await HandleAsync(Command(productId, (await VersionOf(productId)) + 1));

        // Assert
        (await ReadAsync(productId)).Markets.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSnapshotHadNoMarkets_ShouldSetThem()
    {
        // Arrange
        var productId = await SeedLiveAsync();

        // Act
        await HandleAsync(Command(productId, 100, "DE"));

        // Assert
        (await ReadAsync(productId)).Markets.Should().Equal(Market.DE);
    }

    [Theory]
    [InlineData("de", "DE")]
    [InlineData("  by ", "BY")]
    public async Task Handle_WhenCodeIsLowercaseOrPadded_ShouldNormalizeIt(string code, string expected)
    {
        // Arrange
        var productId = await SeedLiveAsync();

        // Act
        await HandleAsync(Command(productId, 100, code));

        // Assert
        (await ReadAsync(productId)).Markets.Single().Code.Should().Be(expected);
    }

    [Fact]
    public async Task Handle_ShouldNotChangeVisibilityOrOtherProductsOrCarts()
    {
        // Arrange
        var productId = await SeedLiveAsync(visible: false);
        var otherId = await SeedLiveAsync(markets: [Market.DE]);
        var otherBefore = await ReadAsync(otherId);
        var buyerId = Guid.NewGuid();
        var cart = new CartBuilder().WithBuyerId(buyerId).WithItem(productId).Build();
        await SeedCartAsync(cart);

        // Act
        await HandleAsync(Command(productId, 100, "BY"));

        // Assert
        var other = await ReadAsync(otherId);
        var stored = (await ReadCartAsync(buyerId))!;
        using var _ = new AssertionScope();
        (await ReadAsync(productId)).IsVisiblePublicly.Should().BeFalse();
        other.Version.Should().Be(otherBefore.Version);
        other.Markets.Should().Equal(Market.DE);
        stored.Version.Should().Be(cart.Version);
        stored.Items.Single().IsAvailable.Should().BeTrue();
    }

    [Theory]
    [InlineData("DE", "DE,BY")]
    [InlineData("DE,BY", "DE")]
    [InlineData("DE", "BY")]
    [InlineData("DE", "")]
    [InlineData("", "DE")]
    public async Task Handle_WhenSetOfMarketsChanges_ShouldPublishSyncRequestForThatProductOnce(
        string before, string after)
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: Parse(before));

        // Act
        await HandleAsync(Command(productId, 100, after.Split(',', StringSplitOptions.RemoveEmptyEntries)));

        // Assert
        AssertSyncRequestedFor(productId);
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData("DE,BY", "DE,BY")]
    [InlineData("DE,BY", "BY,DE")]
    [InlineData("", "")]
    public async Task Handle_WhenSetOfMarketsIsTheSame_ShouldApplyVersionButNotPublish(string before, string after)
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: Parse(before));

        // Act
        await HandleAsync(Command(productId, 100, after.Split(',', StringSplitOptions.RemoveEmptyEntries)));

        // Assert
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.Version.Should().Be(100);
        snapshot.UpdatedAt.Should().Be(Now);
        _publish.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenMessageContainsDuplicateCodes_ShouldStoreEachMarketOnce()
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);

        // Act
        await HandleAsync(Command(productId, 100, "DE", "de", " DE "));

        // Assert
        using var _ = new AssertionScope();
        (await ReadAsync(productId)).Markets.Should().Equal(Market.DE);
        _publish.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenDuplicatesAreMixedWithNewMarkets_ShouldPreserveFirstOccurrenceOrder()
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);

        // Act
        await HandleAsync(Command(productId, 100, "BY", "DE", "BY", "FR", "DE"));

        // Assert
        (await ReadAsync(productId)).Markets.Should().Equal(Market.BY, Market.DE, Market.FR);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    public async Task Handle_WhenVersionIsNotNewer_ShouldRecordOutdatedMetricAndChangeNothing(long offset)
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);
        var before = await ReadAsync(productId);

        // Act
        await HandleAsync(Command(productId, before.Version + offset, "BY"));

        // Assert
        var after = await ReadAsync(productId);
        using var _ = new AssertionScope();
        after.Markets.Should().Equal(Market.DE);
        after.Version.Should().Be(before.Version);
        after.UpdatedAt.Should().Be(before.UpdatedAt);
        _metrics.Received(1).RecordSnapshotOutdated(nameof(UpdateProductSnapshotMarketsCommand));
        _publish.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwice_ShouldApplyAndPublishOnce()
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);
        var command = Command(productId, 100, "BY");

        // Act
        await HandleAsync(command);
        Time.Advance(TimeSpan.FromMinutes(1));
        await HandleAsync(command);

        // Assert
        using var _ = new AssertionScope();
        (await ReadAsync(productId)).UpdatedAt.Should().Be(Now);
        AssertSyncRequestedFor(productId);       
        _metrics.Received(1).RecordSnapshotOutdated(nameof(UpdateProductSnapshotMarketsCommand));
    }

    [Fact]
    public async Task Handle_WhenMessagesArriveOutOfOrder_ShouldKeepNewestMarkets()
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);

        // Act
        await HandleAsync(Command(productId, 200, "BY"));
        await HandleAsync(Command(productId, 150, "FR"));

        // Assert
        using var _ = new AssertionScope();
        (await ReadAsync(productId)).Markets.Should().Equal(Market.BY);
        _metrics.Received(1).RecordSnapshotOutdated(nameof(UpdateProductSnapshotMarketsCommand));
    }

    [Fact]
    public async Task Handle_WhenVisibilityMessageHasLowerVersionThanAppliedMarkets_ShouldDropVisibilityUpdate()
    {
        // Arrange
        var productId = await SeedLiveAsync(visible: true);
        await HandleAsync(Command(productId, 200, "DE"));

        // Act
        await using var context = Db.CreateContext();
        await new UpdateProductSnapshotCommandHandler(context, _publish, _metrics, Time)
            .Handle(new UpdateProductSnapshotCommand(productId, false, 150), CancellationToken.None);

        // Assert
        (await ReadAsync(productId)).IsVisiblePublicly.Should().BeTrue();
    }

    [Theory]
    [InlineData("XX")]
    [InlineData("")]
    [InlineData("DEU")]
    public async Task Handle_WhenAllMarketsAreUnknown_ShouldApplyEmptyListAndLogWarningPerCode(string code)
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);
        var before = await ReadAsync(productId);

        // Act
        var act = () => HandleAsync(Command(productId, before.Version + 1, code));

        // Assert
        await act.Should().NotThrowAsync();
        var after = await ReadAsync(productId);
        using var _ = new AssertionScope();
        after.Markets.Should().BeEmpty();
        after.Version.Should().Be(before.Version + 1);
        AssertSyncRequestedFor(productId);
        _logger.Collector.GetSnapshot().Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }

    [Fact]
    public async Task Handle_WhenSomeMarketsAreUnknown_ShouldApplyKnownOnesAndLogWarningForEachUnknown()
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);
        var before = await ReadAsync(productId);

        // Act
        await HandleAsync(Command(productId, before.Version + 1, "BY", "XX", "PL"));

        // Assert
        var after = await ReadAsync(productId);
        var warnings = _logger.Collector.GetSnapshot();
        using var _ = new AssertionScope();
        after.Markets.Should().Equal(Market.BY);
        after.Version.Should().Be(before.Version + 1);
        warnings.Should().HaveCount(2);
        warnings.Should().OnlyContain(r => r.Level == LogLevel.Warning);
        warnings.Select(r => r.Message).Should().Contain(m => m.Contains("XX"))
            .And.Contain(m => m.Contains("PL"));
        AssertSyncRequestedFor(productId);
    }

    [Fact]
    public async Task Handle_WhenUnknownMarketIsAddedToExistingSet_ShouldNotPublishAndStillApplyVersion()
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);

        // Act
        await HandleAsync(Command(productId, 100, "DE", "PL"));

        // Assert
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.Markets.Should().Equal(Market.DE);
        snapshot.Version.Should().Be(100);
        _publish.ReceivedCalls().Should().BeEmpty();
        _logger.Collector.GetSnapshot().Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenMarketIsUnknownAndSnapshotDoesNotExist_ShouldThrowNotFoundAfterLogging()
    {
        // Arrange
        var act = () => HandleAsync(Command(Guid.NewGuid(), 1, "XX"));

        // Assert
        await act.Should().ThrowAsync<SnapshotNotFoundException>();
    }

    [Fact]
    public async Task Handle_WhenSnapshotDoesNotExist_ShouldRecordMetricAndThrowSoBrokerRetries()
    {
        // Arrange
        var productId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(Command(productId, 2, "DE"));

        // Assert
        await act.Should().ThrowAsync<SnapshotNotFoundException>();
        using var _ = new AssertionScope();
        _metrics.Received(1).RecordSnapshotNotFound("Product");
        _publish.ReceivedCalls().Should().BeEmpty();
        await using var context = Db.CreateContext();
        (await context.ProductSnapshots.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenSnapshotAppearsAfterFirstAttempt_ShouldApplyOnRedelivery()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var command = Command(productId, 2, "DE");
        await FluentActions.Awaiting(() => HandleAsync(command)).Should().ThrowAsync<SnapshotNotFoundException>();

        // Act
        await SeedSnapshotAsync(new ProductSnapshotBuilder().WithProductId(productId).WithVersion(1).Build());
        await HandleAsync(command);

        // Assert
        using var _ = new AssertionScope();
        (await ReadAsync(productId)).Markets.Should().Equal(Market.DE);
        AssertSyncRequestedFor(productId);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task Handle_WhenTombstoneExists_ShouldStaySilentAndChangeNothing(long version)
    {
        // Arrange
        var productId = Guid.NewGuid();
        var at = Now.AddMinutes(-5);
        await SeedSnapshotAsync(Domain.Snapshots.ProductSnapshot.CreateTombstone(productId, at, version: 7));

        // Act
        var act = () => HandleAsync(Command(productId, version, "DE"));

        // Assert
        await act.Should().NotThrowAsync();
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.Markets.Should().BeEmpty();
        snapshot.Version.Should().Be(7);
        snapshot.UpdatedAt.Should().Be(at);
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenRegularSnapshotWasDeleted_ShouldStaySilentAndKeepOldMarkets()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await SeedSnapshotAsync(new ProductSnapshotBuilder()
            .WithProductId(productId).WithMarkets(Market.DE).Deleted().Build());
        var before = await ReadAsync(productId);

        // Act
        await HandleAsync(Command(productId, before.Version + 10, "BY"));

        // Assert
        var after = await ReadAsync(productId);
        using var _ = new AssertionScope();
        after.Markets.Should().Equal(Market.DE);
        after.Version.Should().Be(before.Version);
        _publish.ReceivedCalls().Should().BeEmpty();
        _metrics.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSaveFails_ShouldPropagateAndKeepMarketsIntact()
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);
        var before = await ReadAsync(productId);

        // Act
        var act = () => HandleAsync(Command(productId, before.Version + 1, "BY"), new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        var after = await ReadAsync(productId);
        using var _ = new AssertionScope();
        after.Markets.Should().Equal(Market.DE);
        after.Version.Should().Be(before.Version);
        AssertSyncRequestedFor(productId);
    }

    [Fact]
    public async Task Handle_WhenPublishFails_ShouldPropagateAndNotApplyMarkets()
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);
        var before = await ReadAsync(productId);
        _publish.Publish(Arg.Any<SyncCartItemsMarketRequested>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("broker down")));

        // Act
        var act = () => HandleAsync(Command(productId, before.Version + 1, "BY"));

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        (await ReadAsync(productId)).Markets.Should().Equal(Market.DE);
    }

    [Fact]
    public async Task Handle_WhenSnapshotIsChangedConcurrently_ShouldThrowConcurrencyExceptionAndApplyOnRedelivery()
    {
        // Arrange
        var productId = await SeedLiveAsync(markets: [Market.DE]);
        var start = await VersionOf(productId);

        var competitor = new RunOnceBeforeSaveInterceptor(async () =>
        {
            await using var other = Db.CreateContext();
            var s = await other.ProductSnapshots.SingleAsync(p => p.ProductId == productId);
            s.TryApply(false, Now, start + 1);
            await other.SaveChangesAsync();
        });

        // Act
        var first = () => HandleAsync(Command(productId, start + 2, "BY"), competitor);

        // Assert
        await first.Should().ThrowAsync<DbUpdateConcurrencyException>();

        await HandleAsync(Command(productId, start + 2, "BY"));
        var snapshot = await ReadAsync(productId);
        using var _ = new AssertionScope();
        snapshot.Markets.Should().Equal(Market.BY);
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.Version.Should().Be(start + 2);
    }

    private static Market[] Parse(string codes) =>
        [.. codes.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(c => Market.Create(c).Value)];
}