using CartService.Application.Features.Commands.ChangeCartItemQuantity;
using CartService.IntegrationTests.Infrastructure;
using CartService.Tests.Infrastructure.Interceptors;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using migApp.Shared.Results;
using CartService.Tests.Infrastructure;
using CartService.Infrastructure.Behaviours;

namespace CartService.IntegrationTests.Application.Features.Commands.ChangeCartItemQuantity;

[Collection(DatabaseCollection.Name)]
public class ConcurrencyRetryIntegrationTests(SqlServerFixture db) : HandlerTestBase(db)
{
    private async Task<Result> ChangeAsync(
        ChangeCartItemQuantityCommand command, bool withRetry, params IInterceptor[] interceptors)
    {
        await using var context = Db.CreateContext(interceptors);
        var handler = new ChangeCartItemQuantityCommandHandler(context, Time);

        if (!withRetry)
            return await handler.Handle(command, CancellationToken.None);

        var behavior = new ConcurrencyRetryBehavior<ChangeCartItemQuantityCommand, Result>(
            context, NullLogger<ConcurrencyRetryBehavior<ChangeCartItemQuantityCommand, Result>>.Instance);
        return await behavior.Handle(command, ct => handler.Handle(command, CancellationToken.None), default);
    }

    private async Task<(Guid BuyerId, Guid VariantA, Guid VariantB)> SeedTwoItemCartAsync()
    {
        var buyerId = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await SeedCartAsync(new CartBuilder().WithBuyerId(buyerId)
            .WithItem(Guid.NewGuid(), 2, a)
            .WithItem(Guid.NewGuid(), 2, b)
            .Build());
        await SeedInventoryAsync(a, 20);
        await SeedInventoryAsync(b, 20);
        return (buyerId, a, b);
    }

    [Fact]
    public async Task Handle_WhenAnotherRequestChangesCartFirst_ShouldRetryAndKeepBothChanges()
    {
        // Arrange
        var (buyerId, a, b) = await SeedTwoItemCartAsync();
        var competitor = new RunOnceBeforeSaveInterceptor(
            () => ChangeAsync(new(buyerId, b, 7), withRetry: false));

        // Act
        var result = await ChangeAsync(new(buyerId, a, 5), withRetry: true, competitor);

        // Assert
        var cart = await ReadCartAsync(buyerId);
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        cart!.Items.Single(i => i.VariantId == a).Quantity.Should().Be(Qty.Of(5));
        cart.Items.Single(i => i.VariantId == b).Quantity.Should().Be(Qty.Of(7));
    }

    [Fact]
    public async Task Handle_WhenAnotherRequestChangesCartFirstAndNoRetry_ShouldThrowConcurrencyException()
    {
        // Arrange
        var (buyerId, a, b) = await SeedTwoItemCartAsync();
        var competitor = new RunOnceBeforeSaveInterceptor(
            () => ChangeAsync(new(buyerId, b, 7), withRetry: false));

        // Act
        var act = () => ChangeAsync(new(buyerId, a, 5), withRetry: false, competitor);

        // Assert
        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }
}
