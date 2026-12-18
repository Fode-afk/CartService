using CartService.Application.Features.Commands.ClearCart;
using CartService.Application.Interfaces.Data;
using CartService.Domain.Errors;
using CartService.Infrastructure.Behaviours;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using migApp.Shared.Results;
using NSubstitute;

namespace CartService.UnitTests.Infrastructure.Behaviors;

public class ConcurrencyRetryBehaviorTests
{
    private static readonly ClearCartCommand Command = new(Guid.NewGuid());

    private readonly IAppDbContext _context = Substitute.For<IAppDbContext>();
    private readonly ConcurrencyRetryBehavior<ClearCartCommand, Result> _behavior;

    private readonly FakeLogger<ConcurrencyRetryBehavior<ClearCartCommand, Result>> _logger = new();

    public ConcurrencyRetryBehaviorTests() => _behavior = new(_context, _logger);

    private static DbUpdateConcurrencyException ConcurrencyConflict() => new("conflict");

    [Fact]
    public async Task Handle_WhenNextSucceeds_ShouldReturnItsResultWithoutRetryOrTrackerReset()
    {
        // Arrange
        var calls = 0;

        // Act
        var result = await _behavior.Handle(Command, _ => { calls++; return Task.FromResult(Result.Ok()); }, default);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        calls.Should().Be(1);
        _context.DidNotReceive().ClearChangeTracker();
    }

    [Fact]
    public async Task Handle_WhenNextReturnsFailure_ShouldReturnItAsIsAndNotRetry()
    {
        // Arrange
        var calls = 0;

        // Act
        var result = await _behavior.Handle(
            Command, _ => { calls++; return Task.FromResult<Result>(CartErrors.NotFound()); }, default);

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartErrors.NotFound());
        calls.Should().Be(1);
        _context.DidNotReceive().ClearChangeTracker();
    }

    [Fact]
    public async Task Handle_WhenNextThrowsOnceThenSucceeds_ShouldRetryAndReturnSuccess()
    {
        // Arrange
        var calls = 0;

        // Act
        var result = await _behavior.Handle(Command, _ =>
        {
            if (++calls == 1) throw ConcurrencyConflict();
            return Task.FromResult(Result.Ok());
        }, default);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        calls.Should().Be(2);
    }

    [Fact]
    public async Task Handle_WhenRetrying_ShouldResetChangeTrackerBeforeEachNewAttempt()
    {
        // Arrange
        var log = new List<string>();
        _context.When(c => c.ClearChangeTracker()).Do(_ => log.Add("clear"));

        // Act
        await _behavior.Handle(Command, _ =>
        {
            log.Add("next");
            if (log.Count(e => e == "next") <= 2) throw ConcurrencyConflict();
            return Task.FromResult(Result.Ok());
        }, default);

        // Assert
        log.Should().Equal("next", "clear", "next", "clear", "next");
    }

    [Fact]
    public async Task Handle_WhenNextAlwaysThrowsConflict_ShouldReturnConflictAfterThreeAttempts()
    {
        // Arrange
        var calls = 0;

        // Act
        var result = await _behavior.Handle(Command, _ => { calls++; throw ConcurrencyConflict(); }, default);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartErrors.Conflict());
        calls.Should().Be(3);
    }

    [Fact]
    public async Task Handle_WhenAttemptsAreExhausted_ShouldStillResetTrackerSoContextIsClean()
    {
        // Act
        await _behavior.Handle(Command, _ => throw ConcurrencyConflict(), default);

        // Assert
        _context.Received(3).ClearChangeTracker();
    }

    [Fact]
    public async Task Handle_WhenSecondAttemptFailsWithDomainError_ShouldReturnItWithoutFurtherRetries()
    {
        // Arrange
        var calls = 0;

        // Act
        var result = await _behavior.Handle(Command, _ =>
        {
            if (++calls == 1) throw ConcurrencyConflict();
            return Task.FromResult<Result>(CartItemErrors.NotFound());
        }, default);

        // Assert
        using var _ = new AssertionScope();
        result.Error.Should().Be(CartItemErrors.NotFound());
        calls.Should().Be(2);
    }

    [Fact]
    public async Task Handle_WhenNextThrowsPlainDbUpdateException_ShouldNotRetry()
    {
        // Arrange
        var calls = 0;

        // Act
        var act = () => _behavior.Handle(Command, _ => { calls++; throw new DbUpdateException("unique"); }, default);

        // Assert
        var exception = await act.Should().ThrowAsync<DbUpdateException>();
        exception.Which.Should().NotBeOfType<DbUpdateConcurrencyException>();
        calls.Should().Be(1);
        _context.DidNotReceive().ClearChangeTracker();
    }

    [Fact]
    public async Task Handle_WhenNextThrowsOtherException_ShouldNotSwallowOrRetry()
    {
        // Arrange
        var calls = 0;

        // Act
        var act = () => _behavior.Handle(Command, _ => { calls++; throw new InvalidOperationException(); }, default);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        calls.Should().Be(1);
    }

    [Fact]
    public async Task Handle_ShouldPassCancellationTokenToNext()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        CancellationToken received = default;

        // Act
        await _behavior.Handle(Command, ct => { received = ct; return Task.FromResult(Result.Ok()); }, cts.Token);

        // Assert
        received.Should().Be(cts.Token);
    }

    [Fact]
    public async Task Handle_WhenCancelledDuringBackoff_ShouldStopRetrying()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var calls = 0;

        // Act
        var act = () => _behavior.Handle(Command, _ =>
        {
            calls++;
            cts.Cancel();
            throw ConcurrencyConflict();
        }, cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        calls.Should().Be(1);
    }

    [Fact]
    public async Task Handle_WhenNextSucceeds_ShouldNotLog()
    {
        // Act
        await _behavior.Handle(Command, _ => Task.FromResult(Result.Ok()), default);

        // Assert
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenRetrySucceeds_ShouldLogSingleWarningWithRequestNameAndException()
    {
        // Arrange
        var calls = 0;

        // Act
        await _behavior.Handle(Command, _ =>
        {
            if (++calls == 1) throw ConcurrencyConflict();
            return Task.FromResult(Result.Ok());
        }, default);

        // Assert
        var record = _logger.Collector.GetSnapshot().Should().ContainSingle().Subject;
        using var _ = new AssertionScope();
        record.Level.Should().Be(LogLevel.Warning);
        record.Message.Should().Contain(nameof(ClearCartCommand));
        record.Exception.Should().BeOfType<DbUpdateConcurrencyException>();
    }

    [Fact]
    public async Task Handle_WhenAttemptsAreExhausted_ShouldLogWarningPerRetryAndErrorAtTheEnd()
    {
        // Act
        await _behavior.Handle(Command, _ => throw ConcurrencyConflict(), default);

        // Assert
        _logger.Collector.GetSnapshot().Select(r => r.Level)
            .Should().Equal(LogLevel.Warning, LogLevel.Warning, LogLevel.Error);
    }

    [Fact]
    public async Task Handle_WhenNextReturnsDomainFailure_ShouldNotLog()
    {
        // Act
        await _behavior.Handle(Command, _ => Task.FromResult<Result>(CartErrors.NotFound()), default);

        // Assert
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WhenOtherExceptionIsThrown_ShouldNotLogItAsConflict()
    {
        // Act
        var act = () => _behavior.Handle(Command, _ => throw new InvalidOperationException(), default);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        _logger.Collector.GetSnapshot().Should().BeEmpty();
    }
}