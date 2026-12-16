using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using migApp.Shared.Domain.Primitives;
using NSubstitute;

namespace CartService.UnitTests.Infrastructure.DomainEvents;

public abstract class DomainEventsDispatcherTestsBase
{
    public interface ITestEvent : IDomainEvent { int Id { get; } }
    public sealed record EventA(int Id) : ITestEvent;
    public sealed record EventB(int Id) : ITestEvent;

    protected readonly ServiceCollection Services = new();

    protected readonly List<string> Log = [];

    public static string Describe(object e) => $"{e.GetType().Name}#{(e as ITestEvent)?.Id}";

    protected abstract void AddHandler<TEvent>(string name, Func<TEvent, CancellationToken, Task>? action = null)
        where TEvent : IDomainEvent;

    protected abstract Task DispatchWith(
        IServiceProvider provider, IEnumerable<IDomainEvent> events, CancellationToken ct = default);

    protected Task Dispatch(params IDomainEvent[] events) =>
        DispatchWith(Services.BuildServiceProvider(), events);

    [Fact]
    public async Task Dispatch_ShouldCallHandlerOfEvent()
    {
        // Arrange
        AddHandler<EventA>("h");

        // Act
        
        await Dispatch(new EventA(1));

        // Assert
        Log.Should().Equal("h:EventA#1");
    }

    [Fact]
    public async Task Dispatch_WhenEventHasSeveralHandlers_ShouldCallAllInRegistrationOrder()
    {
        // Arrange
        AddHandler<EventA>("first");
        AddHandler<EventA>("second");
        AddHandler<EventA>("third");

        // Act
        await Dispatch(new EventA(1));

        // Assert
        Log.Should().Equal("first:EventA#1", "second:EventA#1", "third:EventA#1");
    }

    [Fact]
    public async Task Dispatch_ShouldNotCallHandlersOfOtherEventTypes()
    {
        // Arrange
        AddHandler<EventB>("b");

        // Act
        await Dispatch(new EventA(1));

        // Assert
        Log.Should().BeEmpty();
    }

    [Fact]
    public async Task Dispatch_WithSeveralEvents_ShouldHandleThemInOrderOneByOne()
    {
        // Arrange
        AddHandler<EventA>("a1");
        AddHandler<EventA>("a2");
        AddHandler<EventB>("b");

        // Act
        await Dispatch(new EventA(1), new EventB(2), new EventA(3));

        // Assert
        Log.Should().Equal(
            "a1:EventA#1", "a2:EventA#1",
            "b:EventB#2",
            "a1:EventA#3", "a2:EventA#3");
    }

    [Fact]
    public async Task Dispatch_WhenSameEventIsRaisedTwice_ShouldHandleBothOccurrences()
    {
        // Arrange
        AddHandler<EventA>("h");
        var evt = new EventA(1);

        // Act
        await Dispatch(evt, evt);

        // Assert
        Log.Should().Equal("h:EventA#1", "h:EventA#1");
    }

    [Fact]
    public async Task Dispatch_WhenEventHasNoHandlers_ShouldCompleteWithoutError()
    {
        // Act
        var act = () => Dispatch(new EventA(1));

        // Assert
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Dispatch_WithNoEvents_ShouldNotTouchServiceProvider()
    {
        // Arrange
        var provider = Substitute.For<IServiceProvider>();

        // Act
        await DispatchWith(provider, []);

        // Assert
        provider.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Dispatch_ShouldRouteByRuntimeTypeOfEvent()
    {
        // Arrange
        AddHandler<EventA>("a");
        AddHandler<EventB>("b");
        IReadOnlyList<IDomainEvent> events = [new EventB(1), new EventA(2)];

        // Act
        await DispatchWith(Services.BuildServiceProvider(), events);

        // Assert
        Log.Should().Equal("b:EventB#1", "a:EventA#2");
    }

    [Fact]
    public async Task Dispatch_WhenHandlerIsRegisteredForInterfaceOfEvent_ShouldNotCallIt()
    {
        // Arrange
        AddHandler<ITestEvent>("by-interface");

        // Act
        await Dispatch(new EventA(1));

        // Assert
        Log.Should().BeEmpty();
    }

    [Fact]
    public async Task Dispatch_ShouldPassSameEventInstanceAndCancellationTokenToHandler()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var evt = new EventA(1);
        EventA? receivedEvent = null;
        var receivedToken = CancellationToken.None;

        AddHandler<EventA>("h", (e, ct) =>
        {
            receivedEvent = e;
            receivedToken = ct;
            return Task.CompletedTask;
        });

        // Act
        await DispatchWith(Services.BuildServiceProvider(), [evt], cts.Token);

        // Assert
        receivedEvent.Should().BeSameAs(evt);
        receivedToken.Should().Be(cts.Token);
    }

    [Fact]
    public async Task Dispatch_ShouldAwaitEachHandlerBeforeStartingTheNext()
    {
        // Arrange
        var gate = new TaskCompletionSource();
        AddHandler<EventA>("first", (_, _) => gate.Task);
        AddHandler<EventA>("second");

        // Act
        var dispatching = Dispatch(new EventA(1));

        // Assert
        Log.Should().Equal("first:EventA#1");

        gate.SetResult();
        await dispatching;

        Log.Should().Equal("first:EventA#1", "second:EventA#1");
    }

    [Fact]
    public async Task Dispatch_WhenHandlerThrows_ShouldPropagateAndSkipRemainingHandlersAndEvents()
    {
        // Arrange
        AddHandler<EventA>("first", (_, _) => throw new InvalidOperationException("boom"));
        AddHandler<EventA>("second");
        AddHandler<EventB>("other-event");

        // Act
        var act = () => Dispatch(new EventA(1), new EventB(2));

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
        Log.Should().Equal("first:EventA#1");
    }

    [Fact]
    public async Task Dispatch_WhenFirstEventSucceedsAndSecondFails_ShouldKeepEffectsOfFirst()
    {
        // Arrange
        AddHandler<EventA>("a");
        AddHandler<EventB>("b", (_, _) => throw new InvalidOperationException());

        // Act
        var act = () => Dispatch(new EventA(1), new EventB(2));

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        Log.Should().Equal("a:EventA#1", "b:EventB#2");
    }

    [Fact]
    public async Task Dispatch_WithDifferentServiceProviders_ShouldUseHandlersOfEachProvider()
    {
        // Arrange
        AddHandler<EventA>("one");
        var firstProvider = Services.BuildServiceProvider();
        AddHandler<EventA>("two");
        var secondProvider = Services.BuildServiceProvider();

        // Act
        await DispatchWith(firstProvider, [new EventA(1)]);
        var afterFirst = Log.ToList();
        Log.Clear();
        await DispatchWith(secondProvider, [new EventA(1)]);

        // Assert
        afterFirst.Should().Equal("one:EventA#1");
        Log.Should().Equal("one:EventA#1", "two:EventA#1");
    }
}