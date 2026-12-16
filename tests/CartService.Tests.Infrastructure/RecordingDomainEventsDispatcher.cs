using CartService.Infrastructure.DomainEvents;
using migApp.Shared.Domain.Primitives;

namespace CartService.Tests.Infrastructure;

public sealed class RecordingDomainEventsDispatcher : IDomainEventsDispatcher
{
    public List<string> Calls { get; } = [];
    public List<IReadOnlyList<IDomainEvent>> PreBatches { get; } = [];
    public List<IReadOnlyList<IDomainEvent>> PostBatches { get; } = [];

    public Func<IReadOnlyList<IDomainEvent>, Task>? OnPreCommit { get; set; }
    public Func<IReadOnlyList<IDomainEvent>, Task>? OnPostCommit { get; set; }

    public async Task DispatchPreCommitDomainEventsAsync(
        IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default)
    {
        var batch = domainEvents.ToList();
        Calls.Add("pre");
        PreBatches.Add(batch);

        if (OnPreCommit is not null)
            await OnPreCommit(batch);
    }

    public async Task DispatchPostCommitDomainEventsAsync(
        IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default)
    {
        var batch = domainEvents.ToList();
        Calls.Add("post");
        PostBatches.Add(batch);

        if (OnPostCommit is not null)
            await OnPostCommit(batch);
    }
}