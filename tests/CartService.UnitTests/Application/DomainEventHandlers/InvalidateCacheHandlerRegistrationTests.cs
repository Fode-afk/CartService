using CartService.Application.Caching;
using CartService.Application.DependencyInjection;
using CartService.Application.Features.DomainEventHandlers;
using CartService.UnitTests.Architecture;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using migApp.Shared.Domain.Primitives;
using ZiggyCreatures.Caching.Fusion;

namespace CartService.UnitTests.Application.DomainEventHandlers;

public class InvalidateCacheHandlerRegistrationTests
{
    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddFusionCache();

        services.AddApplication();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Theory]
    [MemberData(nameof(DomainEventsTests.AllEvents), MemberType = typeof(DomainEventsTests))]
    public void EveryCartEvent_ShouldHaveInvalidateCacheHandlerRegistered(Type eventType)
    {
        // Arrange
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var handlerType = typeof(IPostCommitDomainEventHandler<>).MakeGenericType(eventType);

        // Act
        var handlers = scope.ServiceProvider.GetServices(handlerType).ToList();

        // Assert
        handlers.Should().ContainSingle(h =>
            h!.GetType() == typeof(InvalidateCacheHandler<>).MakeGenericType(eventType));
    }

    [Theory]
    [MemberData(nameof(DomainEventsTests.AllEvents), MemberType = typeof(DomainEventsTests))]
    public async Task EveryCartEvent_WhenHandled_ShouldRemoveCachedCart(Type eventType)
    {
        // Arrange
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var cache = scope.ServiceProvider.GetRequiredService<IFusionCache>();
        var buyerId = Guid.NewGuid();
        await cache.SetAsync(CacheKeys.CartByBuyerId(buyerId), "cached");

        var domainEvent = Activator.CreateInstance(eventType, buyerId)!;
        var handlerType = typeof(IPostCommitDomainEventHandler<>).MakeGenericType(eventType);
        var handler = scope.ServiceProvider.GetServices(handlerType)
            .Single(h => h!.GetType().Name.StartsWith("InvalidateCacheHandler"))!;

        // Act
        var handle = handler.GetType().GetMethod("Handle", [eventType, typeof(CancellationToken)]);
        handle.Should().NotBeNull();

        await (Task)handle!.Invoke(handler, [domainEvent, CancellationToken.None])!;

        // Assert
        (await cache.TryGetAsync<string>(CacheKeys.CartByBuyerId(buyerId))).HasValue.Should().BeFalse();
    }
}