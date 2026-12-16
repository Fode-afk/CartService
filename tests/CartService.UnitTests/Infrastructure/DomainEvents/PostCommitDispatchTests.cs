using CartService.Infrastructure.DomainEvents;
using Microsoft.Extensions.DependencyInjection;
using migApp.Shared.Domain.Primitives;

namespace CartService.UnitTests.Infrastructure.DomainEvents;

public class PostCommitDispatchTests : DomainEventsDispatcherTestsBase
{
    protected override void AddHandler<TEvent>(string name, Func<TEvent, CancellationToken, Task>? action = null) =>
        Services.AddSingleton<IPostCommitDomainEventHandler<TEvent>>(new Handler<TEvent>(name, Log, action));

    protected override Task DispatchWith(
        IServiceProvider provider, IEnumerable<IDomainEvent> events, CancellationToken ct = default) =>
        new DomainEventsDispatcher(provider).DispatchPostCommitDomainEventsAsync(events, ct);

    private sealed class Handler<TEvent>(
        string name, List<string> log, Func<TEvent, CancellationToken, Task>? action)
        : IPostCommitDomainEventHandler<TEvent> where TEvent : IDomainEvent
    {
        public Task Handle(TEvent notification, CancellationToken cancellationToken)
        {
            log.Add($"{name}:{Describe(notification)}");
            return action?.Invoke(notification, cancellationToken) ?? Task.CompletedTask;
        }
    }
}