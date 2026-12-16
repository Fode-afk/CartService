using CartService.Application.Interfaces.Jobs;
using CartService.Infrastructure.Jobs;
using FluentAssertions;
using Hangfire;
using Hangfire.Common;
using Hangfire.InMemory;
using Hangfire.Server;
using Hangfire.Storage;

namespace CartService.UnitTests.Infrastructure.Jobs;

// TODO: Integration tests with real mssql
public class DisableConcurrentExecutionByArgumentTests : IDisposable
{
    private readonly InMemoryStorage _storage = new();
    private readonly IStorageConnection _connection;
    private readonly DisableConcurrentExecutionByArgumentAttribute _filter = new(0, timeoutInSeconds: 1);

    public DisableConcurrentExecutionByArgumentTests() => _connection = _storage.GetConnection();

    public void Dispose()
    {
        _connection.Dispose();
        _storage.Dispose();
    }

    private PerformContext ContextFor(Guid productId, IStorageConnection? connection = null)
    {
        var job = Job.FromExpression<ISyncCartItemsMarketJob>(j => j.Execute(productId, CancellationToken.None));
        var backgroundJob = new BackgroundJob(Guid.NewGuid().ToString(), job, DateTime.UtcNow);

        return new PerformContext(_storage, connection ?? _connection, backgroundJob, new JobCancellationToken(false));
    }

    private Task PerformOnAnotherWorker(Guid productId) => Task.Run(() =>
    {
        using var connection = _storage.GetConnection();
        Perform(ContextFor(productId, connection));
    });


    private void Perform(PerformContext context) => _filter.OnPerforming(new PerformingContext(context));

    private void Finish(PerformContext context) =>
        _filter.OnPerformed(new PerformedContext(context, null, false, null));

    [Fact]
    public async Task OnPerforming_WhenSameProductIsRunningOnAnotherWorker_ShouldFailWithLockTimeout()
    {
        // Arrange
        var productId = Guid.NewGuid();
        Perform(ContextFor(productId));

        // Act
        var act = () => PerformOnAnotherWorker(productId);

        // Assert
        await act.Should().ThrowAsync<DistributedLockTimeoutException>();
    }

    [Fact]
    public async Task OnPerforming_WhenAnotherProductIsRunningOnAnotherWorker_ShouldNotWait()
    {
        // Arrange
        Perform(ContextFor(Guid.NewGuid()));

        // Act
        var act = () => PerformOnAnotherWorker(Guid.NewGuid());

        // Assert
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task OnPerformed_ShouldReleaseLockSoAnotherWorkerCanStartSameProduct()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var first = ContextFor(productId);
        Perform(first);
        Finish(first);

        // Act
        var act = () => PerformOnAnotherWorker(productId);

        // Assert
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public void OnPerforming_WhenAnotherProductIsRunning_ShouldNotWait()
    {
        // Arrange
        Perform(ContextFor(Guid.NewGuid()));

        // Act
        var act = () => Perform(ContextFor(Guid.NewGuid()));

        // Assert
        act.Should().NotThrow();
    }

    [Fact]
    public void OnPerformed_ShouldReleaseLockSoNextRunOfSameProductCanStart()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var first = ContextFor(productId);
        Perform(first);
        Finish(first);

        // Act
        var act = () => Perform(ContextFor(productId));

        // Assert
        act.Should().NotThrow();
    }

    [Fact]
    public void OnPerformed_WhenLockWasNeverAcquired_ShouldNotThrow()
    {
        // Act
        var act = () => Finish(ContextFor(Guid.NewGuid()));

        // Asserrt
        act.Should().NotThrow();
    }

    [Fact]
    public void SyncCartItemsMarketJob_ShouldBeProtectedByProductIdLock()
    {
        // Arrange
        var method = typeof(SyncCartItemsMarketJob).GetMethod(nameof(SyncCartItemsMarketJob.Execute))!;

        // Assert
        var attribute = method.GetCustomAttributes(typeof(DisableConcurrentExecutionByArgumentAttribute), false)
            .Should().ContainSingle().Subject;

        attribute.Should().NotBeNull();
    }
}