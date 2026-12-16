using CartService.Application.Features.IntegrationEventHandlers.Cart;
using CartService.Application.Interfaces.Metrics;
using CartService.Domain.DomainEvents;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using migApp.Shared.Domain.ValueObjects;
using NSubstitute;
using CartService.Tests.Infrastructure;

namespace CartService.IntegrationTests.Application.Features.IntegrationEventHandlers.Cart;

[Collection(DatabaseCollection.Name)]
public class CreateCartCommandHandlerTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private readonly ICartMetrics _metrics = Substitute.For<ICartMetrics>();
    private readonly FakeLogger<CreateCartCommandHandler> _logger = new();

    private async Task HandleAsync(
        CreateCartCommand command,
        RecordingDomainEventsDispatcher? dispatcher = null,
        params IInterceptor[] interceptors)
    {
        await using var context = dispatcher is null
            ? Db.CreateContext(interceptors)
            : Db.CreateContext(dispatcher, interceptors);

        var handler = new CreateCartCommandHandler(context, _metrics, _logger, Time);

        await handler.Handle(command, CancellationToken.None);
    }

    [Fact]
    public async Task Handle_WhenBuyerHasNoCart_ShouldCreateEmptyNonAnonymousCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();

        // Act
        await HandleAsync(new(buyerId, "DE"));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        cart.Should().NotBeNull();
        cart!.BuyerId.Should().Be(buyerId);
        cart.Market.Should().Be(Market.DE);
        cart.IsAnonymous.Should().BeFalse();
        cart.CreatedAt.Should().Be(Now);
        cart.Items.Should().BeEmpty();
        cart.Version.Should().Be(0);
    }

    [Theory]
    [InlineData("DE", "DE")]
    [InlineData("de", "DE")]
    [InlineData("  by ", "BY")]
    public async Task Handle_WhenMarketCodeIsLowercaseOrPadded_ShouldNormalizeIt(string code, string expected)
    {
        // Arrange
        var buyerId = Guid.NewGuid();

        // Act
        await HandleAsync(new(buyerId, code));

        // Assert
        (await ReadCartAsync(buyerId))!.Market.Code.Should().Be(expected);
    }

    [Fact]
    public async Task Handle_WhenCartIsCreated_ShouldRecordMetricOnce()
    {
        // Act
        await HandleAsync(new(Guid.NewGuid(), "DE"));

        // Assert
        _metrics.Received(1).RecordCartCreated();
    }

    [Fact]
    public async Task Handle_WhenCartIsCreated_ShouldNotLogWarnings()
    {
        // Act
        await HandleAsync(new(Guid.NewGuid(), "DE"));
        
        // Assert
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ShouldCreateCartOnlyForRequestedBuyer()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherId).WithItems(2).Build());

        // Act
        await HandleAsync(new(buyerId, "DE"));

        // Assert
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(2);
        (await ReadCartAsync(otherId))!.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task Handle_WhenCartAlreadyExists_ShouldNotChangeItAndNotRecordMetric()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).WithMarket(Market.DE).WithItem(Guid.NewGuid()).Build();
        await SeedCartAsync(existing);

        // Act
        await HandleAsync(new(buyerId, "DE"));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(1);
        cart!.Id.Should().Be(existing.Id);
        cart.Items.Should().ContainSingle();
        cart.Version.Should().Be(existing.Version);
        _metrics.DidNotReceive().RecordCartCreated();
    }

    [Fact]
    public async Task Handle_WhenCartExistsWithAnotherMarket_ShouldKeepExistingMarket()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithMarket(Market.DE).Build());

        // Act
        await HandleAsync(new(buyerId, "BY"));

        // Assert
        (await ReadCartAsync(buyerId))!.Market.Should().Be(Market.DE);
    }

    [Fact]
    public async Task Handle_WhenCartExistsAndMarketIsInvalid_ShouldStaySilent()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).Build());

        // Act
        await HandleAsync(new(buyerId, "garbage"));

        // Assert
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwice_ShouldCreateSingleCart()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var command = new CreateCartCommand(buyerId, "DE");

        // Act
        await HandleAsync(command);
        await HandleAsync(command);

        // Assert
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(1);
        _metrics.Received(1).RecordCartCreated();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("XX")]
    [InlineData("DEU")]
    [InlineData("1A")]
    public async Task Handle_WhenMarketIsInvalid_ShouldSkipCreationAndLogWarningWithoutThrowing(string code)
    {
        // Arrange
        var buyerId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(new(buyerId, code));

        // Assert
        await act.Should().NotThrowAsync();
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(0);
        _metrics.DidNotReceive().RecordCartCreated();

        var record = _logger.Collector.GetSnapshot().Should().ContainSingle().Subject;
        record.Level.Should().Be(LogLevel.Warning);
        record.Message.Should().Contain("Failed to create Market");
        record.StructuredState.Should().Contain(p => p.Key == "MarketCode" && Equals(p.Value, code));
    }

    [Fact]
    public async Task Handle_WhenCartIsCreated_ShouldDispatchCartCreatedPostCommitWithBuyerId()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(buyerId, "DE"), dispatcher);

        // Assert
        dispatcher.PostBatches.Single().Should().ContainSingle()
            .Which.Should().BeOfType<CartCreatedDomainEvent>().Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public async Task Handle_WhenNothingIsCreated_ShouldNotDispatchEvents()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).Build());
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(buyerId, "DE"), dispatcher);
        await HandleAsync(new(Guid.NewGuid(), "XX"), dispatcher);

        // Assert
        dispatcher.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSaveFails_ShouldPropagateAndNotRecordMetric()
    {
        // Arrange
        var buyerId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(new(buyerId, "DE"), null, new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        using var _ = new AssertionScope();
        _metrics.DidNotReceive().RecordCartCreated();
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenCartIsCreatedConcurrently_ShouldCompleteSilentlyKeepWinnerAndNotRecordMetric()
    {
        // Arrange
        var buyerId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(
            new(buyerId, "DE"), null, new InsertConflictingCartInterceptor(Db, buyerId));

        // Assert
        await act.Should().NotThrowAsync();
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(1);
        _metrics.DidNotReceive().RecordCartCreated();
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenSaveFailsAndCartStillDoesNotExist_ShouldRethrowOriginalException()
    {
        // Arrange
        var buyerId = Guid.NewGuid();

        // Act
        var act = () => HandleAsync(new(buyerId, "DE"), null, new ThrowOnSaveInterceptor());

        // Assert
        var ex = await act.Should().ThrowAsync<DbUpdateException>();
        ex.Which.Message.Should().Be("Simulated save failure");
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Handle_WhenCartIsCreatedConcurrently_ShouldNotCreateDuplicate()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var command = new CreateCartCommand(buyerId, "DE");

        // Act
        await HandleAsync(
            command,
            null,
            new InsertConflictingCartInterceptor(Db, buyerId));

        // Assert
        (await CountCartsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Handle_WhenAnonymousCartExists_ShouldMakeItRegisteredAndKeepItems()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).Anonymous().WithItems(2).Build();
        await SeedCartAsync(existing);

        // Act
        await HandleAsync(new(buyerId, "DE"));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(1);
        cart!.Id.Should().Be(existing.Id);
        cart.IsAnonymous.Should().BeFalse();
        cart.Items.Should().HaveCount(2);
        cart.Version.Should().Be(existing.Version + 1);
        cart.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Handle_WhenAnonymousCartExists_ShouldNotRecordCartCreatedMetricOrLog()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).Anonymous().Build());

        // Act
        await HandleAsync(new(buyerId, "DE"));

        // Assert
        using var _ = new AssertionScope();
        _metrics.DidNotReceive().RecordCartCreated();
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenAnonymousCartExists_ShouldKeepItsMarketAndIgnoreInvalidMarketInMessage()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithMarket(Market.BY).Anonymous().Build());

        // Act
        await HandleAsync(new(buyerId, "garbage"));

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        cart!.IsAnonymous.Should().BeFalse();
        cart.Market.Should().Be(Market.BY);
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenAnonymousCartExists_ShouldDispatchOnlyCartRegisteredPostCommit()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).Anonymous().Build());
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(buyerId, "DE"), dispatcher);

        // Assert
        dispatcher.PostBatches.Single().Should().ContainSingle()
            .Which.Should().BeOfType<CartRegisteredDomainEvent>().Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public async Task Handle_WhenCartIsAlreadyRegistered_ShouldNotDispatchEventsOrTouchDatabase()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).Build();
        await SeedCartAsync(existing);
        var dispatcher = new RecordingDomainEventsDispatcher();

        // Act
        await HandleAsync(new(buyerId, "DE"), dispatcher);

        // Assert
        using var _ = new AssertionScope();
        dispatcher.Calls.Should().BeEmpty();
        (await ReadCartAsync(buyerId))!.Version.Should().Be(existing.Version);
    }

    [Fact]
    public async Task Handle_WhenSameMessageIsDeliveredTwiceForAnonymousCart_ShouldApplyOnlyFirst()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var existing = new CartBuilder().WithBuyerId(buyerId).Anonymous().Build();
        await SeedCartAsync(existing);
        var command = new CreateCartCommand(buyerId, "DE");

        // Act
        await HandleAsync(command);
        Time.Advance(TimeSpan.FromMinutes(1));
        await HandleAsync(command);

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        cart!.Version.Should().Be(existing.Version + 1);
        cart.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Handle_ShouldNotTouchAnonymousCartsOfOtherBuyers()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).Anonymous().Build());
        await SeedCartAsync(new CartBuilder().WithBuyerId(otherId).Anonymous().Build());

        // Act
        await HandleAsync(new(buyerId, "DE"));

        // Assert
        using var _ = new AssertionScope();
        (await ReadCartAsync(buyerId))!.IsAnonymous.Should().BeFalse();
        (await ReadCartAsync(otherId))!.IsAnonymous.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenSavingRegisteredFlagFails_ShouldPropagateAndKeepCartAnonymous()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).Anonymous().Build());

        // Act
        var act = () => HandleAsync(new(buyerId, "DE"), null, new ThrowOnSaveInterceptor());

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        (await ReadCartAsync(buyerId))!.IsAnonymous.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WhenCartIsChangedConcurrently_ShouldThrowConcurrencyExceptionAndSucceedOnRedelivery()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).Anonymous().Build());
        var command = new CreateCartCommand(buyerId, "DE");

        var competitor = new RunOnceBeforeSaveInterceptor(async () =>
        {
            await using var other = Db.CreateContext();
            var cart = await other.Carts.Include(c => c.Items).SingleAsync(c => c.BuyerId == buyerId);
            cart.AddItem(Guid.NewGuid(), Guid.NewGuid(), [Market.DE], Guid.NewGuid(), Qty.Of(1), Qty.Of(10), Now);
            await other.SaveChangesAsync();
        });

        // Act
        var first = () => HandleAsync(command, null, competitor);

        // Assert
        await first.Should().ThrowAsync<DbUpdateConcurrencyException>();
        (await ReadCartAsync(buyerId))!.IsAnonymous.Should().BeTrue();

        await HandleAsync(command);
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        cart!.IsAnonymous.Should().BeFalse();
        cart.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhenExistingCartIsChangedConcurrently_ShouldNotBeSwallowedAsCreationRace()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).Anonymous().Build());

        var competitor = new RunOnceBeforeSaveInterceptor(async () =>
        {
            await using var other = Db.CreateContext();
            var cart = await other.Carts.Include(c => c.Items).SingleAsync(c => c.BuyerId == buyerId);
            cart.AddItem(Guid.NewGuid(), Guid.NewGuid(), [Market.DE], Guid.NewGuid(), Qty.Of(1), Qty.Of(10), Now);
            await other.SaveChangesAsync();
        });

        // Act
        var act = () => HandleAsync(new(buyerId, "DE"), null, competitor);

        // Assert
        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }
}