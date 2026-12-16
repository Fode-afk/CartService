using CartService.Infrastructure.DomainEvents;
using Microsoft.Extensions.DependencyInjection;
using migApp.Shared.Domain.Primitives;
using NSubstitute;

namespace CartService.UnitTests.Infrastructure.DomainEvents;

public class DomainEventsDispatcherSeparationTests
{
    private static readonly DomainEventsDispatcherTestsBase.EventA Event = new(1);

    private readonly IPreCommitDomainEventHandler<DomainEventsDispatcherTestsBase.EventA> _pre =
        Substitute.For<IPreCommitDomainEventHandler<DomainEventsDispatcherTestsBase.EventA>>();

    private readonly IPostCommitDomainEventHandler<DomainEventsDispatcherTestsBase.EventA> _post =
        Substitute.For<IPostCommitDomainEventHandler<DomainEventsDispatcherTestsBase.EventA>>();

    private DomainEventsDispatcher CreateDispatcher()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_pre);
        services.AddSingleton(_post);

        return new DomainEventsDispatcher(services.BuildServiceProvider());
    }

    [Fact]
    public async Task DispatchPreCommit_ShouldCallOnlyPreCommitHandlers()
    {
        // Act
        await CreateDispatcher().DispatchPreCommitDomainEventsAsync([Event]);

        // Assert
        await _pre.Received(1).Handle(Event, Arg.Any<CancellationToken>());
        await _post.DidNotReceive().Handle(Arg.Any<DomainEventsDispatcherTestsBase.EventA>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DispatchPostCommit_ShouldCallOnlyPostCommitHandlers()
    {
        // Act
        await CreateDispatcher().DispatchPostCommitDomainEventsAsync([Event]);

        // Assert
        await _post.Received(1).Handle(Event, Arg.Any<CancellationToken>());
        await _pre.DidNotReceive().Handle(Arg.Any<DomainEventsDispatcherTestsBase.EventA>(), Arg.Any<CancellationToken>());
    }
}