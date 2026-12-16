using CartService.Domain.DomainEvents;
using CartService.Domain.Models;
using CartService.Infrastructure.Data;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Domain.ValueObjects;
using CartService.Tests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;

namespace CartService.IntegrationTests.Infrastructure;

[Collection(DatabaseCollection.Name)]
public class AppDbContextSaveChangesTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private static Cart NewCart(Guid? buyerId = null) =>
        new CartBuilder().WithBuyerId(buyerId ?? Guid.NewGuid()).Build();

    [Fact]
    public async Task SaveChanges_ShouldDispatchPreCommitThenPostCommitWithSameEvents()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        var dispatcher = new RecordingDomainEventsDispatcher();
        await using var context = Db.CreateContext(dispatcher);
        context.Carts.Add(NewCart(buyerId));

        // Act
        await context.SaveChangesAsync();

        // Assert
        using var _ = new AssertionScope();
        dispatcher.Calls.Should().Equal("pre", "post");
        dispatcher.PreBatches.Single().Should().ContainSingle()
            .Which.Should().BeOfType<CartCreatedDomainEvent>().Which.BuyerId.Should().Be(buyerId);
        dispatcher.PostBatches.Single().Should().ContainSingle()
            .Which.Should().BeOfType<CartCreatedDomainEvent>().Which.BuyerId.Should().Be(buyerId);
    }

    [Fact]
    public async Task SaveChanges_ShouldRunPreCommitBeforeWriteAndPostCommitAfterIt()
    {
        // Arrange
        var seen = new List<(string Stage, int Carts)>();
        var dispatcher = new RecordingDomainEventsDispatcher
        {
            OnPreCommit = async _ => seen.Add(("pre", await CountCartsAsync())),
            OnPostCommit = async _ => seen.Add(("post", await CountCartsAsync()))
        };
        await using var context = Db.CreateContext(dispatcher);
        context.Carts.Add(NewCart());

        // Act
        await context.SaveChangesAsync();

        // Assert
        seen.Should().Equal(("pre", 0), ("post", 1));
    }

    [Fact]
    public async Task SaveChanges_ShouldReturnNumberOfWrittenRows()
    {
        // Arrange
        await using var context = Db.CreateContext(new RecordingDomainEventsDispatcher());
        context.Carts.Add(new CartBuilder().WithItems(2).Build());

        // Act
        var rows = await context.SaveChangesAsync();

        // Assert
        rows.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task SaveChanges_WithSeveralAggregates_ShouldDispatchEventsOfAllOfThemInOneBatch()
    {
        // Arrange
        var dispatcher = new RecordingDomainEventsDispatcher();
        await using var context = Db.CreateContext(dispatcher);
        context.Carts.AddRange(NewCart(), NewCart());

        // Act
        await context.SaveChangesAsync();

        // Assert
        using var _ = new AssertionScope();
        dispatcher.PreBatches.Single().Should().HaveCount(2);
        dispatcher.PostBatches.Single().Should().HaveCount(2);
    }

    [Fact]
    public async Task SaveChanges_ShouldIgnoreEventsOfAggregatesNotTrackedByContext()
    {
        // Arrange
        var trackedBuyer = Guid.NewGuid();
        var untracked = NewCart();
        var dispatcher = new RecordingDomainEventsDispatcher();
        await using var context = Db.CreateContext(dispatcher);
        context.Carts.Add(NewCart(trackedBuyer));

        // Act
        await context.SaveChangesAsync();

        // Assert
        using var _ = new AssertionScope();
        dispatcher.PostBatches.Single().Should().ContainSingle()
            .Which.Should().BeOfType<CartCreatedDomainEvent>().Which.BuyerId.Should().Be(trackedBuyer);
        untracked.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public async Task SaveChanges_WhenThereAreNoDomainEvents_ShouldStillCallDispatcherWithEmptyBatches()
    {
        // Arrange
        var dispatcher = new RecordingDomainEventsDispatcher();
        await using var context = Db.CreateContext(dispatcher);
        context.ProductSnapshots.Add(new ProductSnapshotBuilder().Build());

        // Act
        await context.SaveChangesAsync();

        // Assert
        using var _ = new AssertionScope();
        dispatcher.Calls.Should().Equal("pre", "post");
        dispatcher.PreBatches.Single().Should().BeEmpty();
        dispatcher.PostBatches.Single().Should().BeEmpty();
    }

    [Fact]
    public async Task SaveChanges_ShouldClearEventsOfAggregateAfterDispatch()
    {
        // Arrange
        var cart = NewCart();
        await using var context = Db.CreateContext(new RecordingDomainEventsDispatcher());
        context.Carts.Add(cart);

        // Act
        await context.SaveChangesAsync();

        // Assert
        cart.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveChanges_CalledTwice_ShouldNotDispatchSameEventsAgain()
    {
        // Arrange
        var dispatcher = new RecordingDomainEventsDispatcher();
        await using var context = Db.CreateContext(dispatcher);
        context.Carts.Add(NewCart());
        await context.SaveChangesAsync();

        // Act
        await context.SaveChangesAsync();

        // Assert
        using var _ = new AssertionScope();
        dispatcher.PreBatches.Should().HaveCount(2);
        dispatcher.PreBatches[1].Should().BeEmpty();
        dispatcher.PostBatches[1].Should().BeEmpty();
    }

    [Fact]
    public async Task SaveChanges_WhenPreCommitHandlerThrows_ShouldNotWriteSkipPostCommitAndKeepEvents()
    {
        // Arrange
        var cart = NewCart();
        var dispatcher = new RecordingDomainEventsDispatcher
        {
            OnPreCommit = _ => throw new InvalidOperationException("boom")
        };
        await using var context = Db.CreateContext(dispatcher);
        context.Carts.Add(cart);

        // Act
        var act = () => context.SaveChangesAsync();

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(0);
        dispatcher.Calls.Should().Equal("pre");
        cart.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public async Task SaveChanges_WhenWriteFails_ShouldSkipPostCommitAndKeepEvents()
    {
        // Arrange
        var cart = NewCart();
        var dispatcher = new RecordingDomainEventsDispatcher();
        await using var context = Db.CreateContext(dispatcher, new ThrowOnSaveInterceptor());
        context.Carts.Add(cart);

        // Act
        var act = () => context.SaveChangesAsync();

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        using var _ = new AssertionScope();
        dispatcher.Calls.Should().Equal("pre");
        cart.DomainEvents.Should().ContainSingle();
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveChanges_WhenPostCommitHandlerThrows_ShouldPropagateButKeepDataAndClearEvents()
    {
        // Arrange
        var cart = NewCart();
        var dispatcher = new RecordingDomainEventsDispatcher
        {
            OnPostCommit = _ => throw new InvalidOperationException("boom")
        };
        await using var context = Db.CreateContext(dispatcher);
        context.Carts.Add(cart);

        // Act
        var act = () => context.SaveChangesAsync();

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(1);
        cart.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveChanges_AfterPostCommitFailure_ShouldNotDispatchSameEventsAgain()
    {
        // Arrange
        var dispatcher = new RecordingDomainEventsDispatcher
        {
            OnPostCommit = _ => throw new InvalidOperationException("boom")
        };
        await using var context = Db.CreateContext(dispatcher);
        context.Carts.Add(NewCart());
        await FluentActions.Awaiting(() => context.SaveChangesAsync()).Should().ThrowAsync<InvalidOperationException>();
        dispatcher.OnPostCommit = null;

        // Act
        await context.SaveChangesAsync();

        // Assert
        dispatcher.PreBatches[1].Should().BeEmpty();
        dispatcher.PostBatches[1].Should().BeEmpty();
    }

    [Fact]
    public async Task SaveChanges_WhenPreCommitHandlerRaisesEvent_ShouldDeliverItOnlyToPostCommit()
    {
        // Arrange
        var cart = new CartBuilder().WithoutDomainEvents().Build();
        var dispatcher = new RecordingDomainEventsDispatcher
        {
            OnPreCommit = _ =>
            {
                cart.Clear(Now);
                return cart.AddItem(
                    Guid.NewGuid(), Guid.NewGuid(), [Market.DE], Guid.NewGuid(), Qty.Of(1), Qty.Of(10), Now)
                    .IsSuccess ? Task.CompletedTask : Task.CompletedTask;
            }
        };
        await using var context = Db.CreateContext(dispatcher);
        context.Carts.Add(cart);

        // Act
        await context.SaveChangesAsync();

        // Assert
        using var _ = new AssertionScope();
        dispatcher.PreBatches.Single().Should().BeEmpty();
        dispatcher.PostBatches.Single().Should().ContainSingle()
            .Which.Should().BeOfType<CartItemAddedDomainEvent>();
    }

    [Fact]
    public async Task SaveChanges_WhenAggregateIsDeleted_ShouldDispatchItsEventsToPreAndPostCommit()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid()).Build());

        var dispatcher = new RecordingDomainEventsDispatcher();
        await using var context = Db.CreateContext(dispatcher);
        var cart = await context.Carts.Include(c => c.Items).SingleAsync(c => c.BuyerId == buyerId);
        cart.Clear(Now);
        context.Carts.Remove(cart);

        // Act
        await context.SaveChangesAsync();

        // Assert
        using var _ = new AssertionScope();
        dispatcher.PreBatches.Single().Should().ContainSingle().Which.Should().BeOfType<CartClearedDomainEvent>();
        dispatcher.PostBatches.Single().Should().ContainSingle().Which.Should().BeOfType<CartClearedDomainEvent>();
        cart.DomainEvents.Should().BeEmpty();
        (await CountCartsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveChanges_WhenPreCommitHandlerAddsNewAggregate_ShouldDispatchItsEventsToPostCommit()
    {
        // Arrange
        var added = NewCart();
        DbContextHolder? holder = null;
        var dispatcher = new RecordingDomainEventsDispatcher
        {
            OnPreCommit = _ => { holder!.Context.Carts.Add(added); return Task.CompletedTask; }
        };
        await using var context = Db.CreateContext(dispatcher);
        holder = new DbContextHolder(context);

        // Act
        await context.SaveChangesAsync();

        // Assert
        using var _ = new AssertionScope();
        dispatcher.PostBatches.Single().Should().ContainSingle().Which.Should().BeOfType<CartCreatedDomainEvent>();
        (await CountCartsAsync()).Should().Be(1);
    }

    private sealed record DbContextHolder(AppDbContext Context);

    [Fact]
    public async Task SaveChanges_WhenWriteFailsForDeletedAggregate_ShouldKeepItsEvents()
    {
        // Arrange
        var buyerId = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId).WithItem(Guid.NewGuid()).Build());

        var dispatcher = new RecordingDomainEventsDispatcher();
        await using var context = Db.CreateContext(dispatcher, new ThrowOnSaveInterceptor());
        var cart = await context.Carts.Include(c => c.Items).SingleAsync(c => c.BuyerId == buyerId);
        cart.Clear(Now);
        context.Carts.Remove(cart);

        // Act
        var act = () => context.SaveChangesAsync();

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        dispatcher.Calls.Should().Equal("pre");
        cart.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public async Task ClearChangeTracker_ShouldDiscardPendingChangesAndEvents()
    {
        // Arrange
        var dispatcher = new RecordingDomainEventsDispatcher();
        await using var context = Db.CreateContext(dispatcher);
        context.Carts.Add(NewCart());

        // Act
        context.ClearChangeTracker();
        await context.SaveChangesAsync();

        // Assert
        using var _ = new AssertionScope();
        (await CountCartsAsync()).Should().Be(0);
        dispatcher.PreBatches.Single().Should().BeEmpty();
        dispatcher.PostBatches.Single().Should().BeEmpty();
    }
}