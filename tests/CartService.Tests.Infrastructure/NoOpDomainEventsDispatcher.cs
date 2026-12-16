using CartService.Infrastructure.DomainEvents;
using migApp.Shared.Domain.Primitives;

namespace CartService.Tests.Infrastructure;

public sealed class NoOpDomainEventsDispatcher : IDomainEventsDispatcher
{
    public Task DispatchPreCommitDomainEventsAsync(
        IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task DispatchPostCommitDomainEventsAsync(
        IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}