using CartService.Application.Interfaces.Data;
using CartService.Domain.Errors;
using CartService.Infrastructure.Behaviours;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Testing;
using migApp.Shared.Application.Messaging;
using migApp.Shared.Results;
using NSubstitute;

namespace CartService.UnitTests.Infrastructure.Behaviors;

public class ConcurrencyRetryBehaviorGenericResultTests
{
    private sealed record FakeCommand : ICommand;

    private readonly IAppDbContext _context = Substitute.For<IAppDbContext>();
    private readonly ConcurrencyRetryBehavior<FakeCommand, Result<int>> _behavior;

    public ConcurrencyRetryBehaviorGenericResultTests() =>
        _behavior = new(_context, new FakeLogger<ConcurrencyRetryBehavior<FakeCommand, Result<int>>>());

    [Fact]
    public async Task Handle_WhenResponseIsGenericResultAndAttemptsAreExhausted_ShouldReturnTypedConflict()
    {
        // Act
        var result = await _behavior.Handle(
            new FakeCommand(), _ => throw new DbUpdateConcurrencyException("conflict"), default);

        // Assert
        using var _ = new AssertionScope();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(CartErrors.Conflict());
    }

    [Fact]
    public async Task Handle_WhenResponseIsGenericResultAndNextSucceeds_ShouldReturnValueUntouched()
    {
        // Act
        var result = await _behavior.Handle(
            new FakeCommand(), _ => Task.FromResult<Result<int>>(42), default);

        // Assert
        using var _ = new AssertionScope();
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(42);
    }

    [Fact]
    public async Task Handle_WhenResponseIsGenericResultAndRetrySucceeds_ShouldReturnValueFromRetry()
    {
        // Arrange
        var calls = 0;

        // Act
        var result = await _behavior.Handle(new FakeCommand(), _ =>
        {
            if (++calls == 1) throw new DbUpdateConcurrencyException("conflict");
            return Task.FromResult<Result<int>>(7);
        }, default);

        // Assert
        result.Value.Should().Be(7);
    }
}