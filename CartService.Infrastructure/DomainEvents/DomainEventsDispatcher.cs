using Microsoft.Extensions.DependencyInjection;
using migApp.Shared.Domain.Primitives;
using System.Collections.Concurrent;

namespace CartService.Infrastructure.DomainEvents;

internal sealed class DomainEventsDispatcher(IServiceProvider serviceProvider) : IDomainEventsDispatcher
{
    private static readonly ConcurrentDictionary<Type, EventDispatcher> PreCache = new();
    private static readonly ConcurrentDictionary<Type, EventDispatcher> PostCache = new();

    public Task DispatchPreCommitDomainEventsAsync(
        IEnumerable<IDomainEvent> domainEvents, CancellationToken ct = default) =>
        DispatchAsync(domainEvents, PreCache, typeof(PreCommitDispatcher<>), ct);

    public Task DispatchPostCommitDomainEventsAsync(
        IEnumerable<IDomainEvent> domainEvents, CancellationToken ct = default) =>
        DispatchAsync(domainEvents, PostCache, typeof(PostCommitDispatcher<>), ct);

    private async Task DispatchAsync(
        IEnumerable<IDomainEvent> events,
        ConcurrentDictionary<Type, EventDispatcher> cache,
        Type openType,
        CancellationToken ct)
    {
        foreach (var domainEvent in events)
        {
            var dispatcher = cache.GetOrAdd(domainEvent.GetType(), type =>
                (EventDispatcher)Activator.CreateInstance(openType.MakeGenericType(type))!);

            await dispatcher.DispatchAsync(serviceProvider, domainEvent, ct);
        }
    }

    private abstract class EventDispatcher
    {
        public abstract Task DispatchAsync(IServiceProvider sp, IDomainEvent e, CancellationToken ct);
    }

    private sealed class PreCommitDispatcher<TEvent> : EventDispatcher where TEvent : IDomainEvent
    {
        public override async Task DispatchAsync(IServiceProvider sp, IDomainEvent e, CancellationToken ct)
        {
            foreach (var handler in sp.GetServices<IPreCommitDomainEventHandler<TEvent>>())
                await handler.Handle((TEvent)e, ct);
        }
    }

    private sealed class PostCommitDispatcher<TEvent> : EventDispatcher where TEvent : IDomainEvent
    {
        public override async Task DispatchAsync(IServiceProvider sp, IDomainEvent e, CancellationToken ct)
        {
            foreach (var handler in sp.GetServices<IPostCommitDomainEventHandler<TEvent>>())
                await handler.Handle((TEvent)e, ct);
        }
    }
}