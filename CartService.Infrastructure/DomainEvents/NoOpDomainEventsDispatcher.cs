using migApp.Shared.Domain.Primitives;

namespace CartService.Infrastructure.DomainEvents;

internal sealed class NoOpDomainEventsDispatcher : IDomainEventsDispatcher
{
    public Task DispatchPreCommitDomainEventsAsync(
        IEnumerable<IDomainEvent> domainEvents,
        CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task DispatchPostCommitDomainEventsAsync(
        IEnumerable<IDomainEvent> domainEvents,
        CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}