using CartService.Infrastructure.Messaging;
using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CartService.UnitTests.Infrastructure.Messaging;

public class ConcurrencyRetryConfigurationTests
{
    public sealed record TestMessage;

    public sealed class Behavior
    {
        public int Attempts;
        public int FailTimes = int.MaxValue;
        public Func<Exception> Failure = () => new DbUpdateConcurrencyException("conflict");
    }

    public sealed class TestConsumer(Behavior behavior) : IConsumer<TestMessage>
    {
        public Task Consume(ConsumeContext<TestMessage> context)
        {
            if (Interlocked.Increment(ref behavior.Attempts) <= behavior.FailTimes)
                throw behavior.Failure();

            return Task.CompletedTask;
        }
    }

    private static ServiceProvider Build(Behavior behavior) =>
        new ServiceCollection()
            .AddSingleton(behavior)
            .AddMassTransitTestHarness(x =>
            {
                x.AddConsumer<TestConsumer>();
                x.UsingInMemory((context, cfg) =>
                {
                    cfg.UseConcurrencyRetry();
                    cfg.ConfigureEndpoints(context);
                });
            })
            .BuildServiceProvider(true);

    private static async Task<ITestHarness> StartAsync(ServiceProvider provider)
    {
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        await harness.Bus.Publish(new TestMessage());
        return harness;
    }

    [Fact]
    public async Task Consume_WhenConflictHappensOnce_ShouldRetryAndSucceedWithoutFault()
    {
        // Arrange
        var behavior = new Behavior { FailTimes = 1 };
        await using var provider = Build(behavior);

        // Act
        var harness = await StartAsync(provider);

        // Assert
        (await harness.Consumed.Any<TestMessage>()).Should().BeTrue();
        await harness.InactivityTask;

        behavior.Attempts.Should().Be(2);
        (await harness.Published.Any<Fault<TestMessage>>()).Should().BeFalse();
    }

    [Fact]
    public async Task Consume_WhenConflictNeverResolves_ShouldTryThreeTimesAndPublishFault()
    {
        // Arrange
        var behavior = new Behavior();
        await using var provider = Build(behavior);

        // Act
        var harness = await StartAsync(provider);

        // Assert
        (await harness.Published.Any<Fault<TestMessage>>()).Should().BeTrue();

        behavior.Attempts.Should().Be(3);
    }

    [Fact]
    public async Task Consume_WhenOtherExceptionIsThrown_ShouldNotRetry()
    {
        // Arrange
        var behavior = new Behavior { Failure = () => new DbUpdateException("unique") };
        await using var provider = Build(behavior);

        // Act
        var harness = await StartAsync(provider);

        // Assert
        (await harness.Published.Any<Fault<TestMessage>>()).Should().BeTrue();

        behavior.Attempts.Should().Be(1);
    }

    [Fact]
    public async Task Consume_WhenMessageSucceeds_ShouldNotRetry()
    {
        // Arrange
        var behavior = new Behavior { FailTimes = 0 };
        await using var provider = Build(behavior);

        // Act
        var harness = await StartAsync(provider);

        //Assert
        (await harness.Consumed.Any<TestMessage>()).Should().BeTrue();
        await harness.InactivityTask;

        behavior.Attempts.Should().Be(1);
    }
}