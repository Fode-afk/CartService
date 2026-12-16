using CartService.Domain.Enums;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Entities.CartItemTests;

public class TryRestoreTests
{
    private static readonly DateTimeOffset AddedAt = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = AddedAt.AddMinutes(5);

    private static CartItemBuilder SuspendedBuilder(params SuspensionReason[] reasons)
    {
        var builder = new CartItemBuilder().AddedAt(AddedAt);

        foreach (var reason in reasons)
            builder.Suspended(reason);

        return builder;
    }


    [Fact]
    public void TryRestore_WhenReasonExists_ShouldReturnTrue()
    {
        // Arrange
        var item = SuspendedBuilder(SuspensionReason.MarketUnavailable).Build();

        // Act
        var result = item.TryRestore(SuspensionReason.MarketUnavailable, Now);

        // Assert
        result.Should().BeTrue();
    }

    [Fact]
    public void TryRestore_WhenReasonIsTheOnlyOne_ShouldRemoveReasonAndMakeItemAvailable()
    {
        // Arrange
        var item = SuspendedBuilder(SuspensionReason.MarketUnavailable).Build();

        // Act
        item.TryRestore(SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        item.SuspensionReasons.Should().BeEmpty();
        item.IsAvailable.Should().BeTrue();
    }

    [Fact]
    public void TryRestore_WhenReasonExists_ShouldSetUpdatedAt()
    {
        // Arrange
        var item = SuspendedBuilder(SuspensionReason.MarketUnavailable).Build();

        // Act
        item.TryRestore(SuspensionReason.MarketUnavailable, Now);

        // Assert
        item.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void TryRestore_WhenItemHasTwoReasons_ShouldRemoveOnlyRequestedAndStayUnavailable()
    {
        // Arrange
        var item = SuspendedBuilder(SuspensionReason.MarketUnavailable, SuspensionReason.OutOfStock).Build();

        // Act
        var result = item.TryRestore(SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.IsAvailable.Should().BeFalse();
        item.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void TryRestore_WhenAllReasonsRestoredOneByOne_ShouldMakeItemAvailableOnlyAfterLast()
    {
        // Arrange
        var item = SuspendedBuilder(SuspensionReason.MarketUnavailable, SuspensionReason.OutOfStock).Build();

        // Act
        item.TryRestore(SuspensionReason.MarketUnavailable, Now);
        var availableAfterFirst = item.IsAvailable;
        item.TryRestore(SuspensionReason.OutOfStock, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        availableAfterFirst.Should().BeFalse();
        item.IsAvailable.Should().BeTrue();
        item.UpdatedAt.Should().Be(Now.AddMinutes(1));
    }

    [Fact]
    public void TryRestore_WithEqualReasonCreatedSeparately_ShouldRemoveReason()
    {
        // Arrange
        var item = SuspendedBuilder(SuspensionReason.MarketUnavailable).Build();

        // Act
        var result = item.TryRestore(SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        item.SuspensionReasons.Should().BeEmpty();
    }

    [Fact]
    public void TryRestore_WhenItemHasOnlyAnotherReason_ShouldReturnFalseAndNotChangeState()
    {
        // Arrange
        var item = SuspendedBuilder(SuspensionReason.OutOfStock).Build();
        var updatedAtBefore = item.UpdatedAt;

        // Act
        var result = item.TryRestore(SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        item.SuspensionReasons.Should().ContainSingle().Which.Should().Be(SuspensionReason.OutOfStock);
        item.IsAvailable.Should().BeFalse();
        item.UpdatedAt.Should().Be(updatedAtBefore);
    }

    [Fact]
    public void TryRestore_WhenItemIsNotSuspended_ShouldReturnFalseAndNotChangeState()
    {
        // Arrange
        var item = SuspendedBuilder().Build();

        // Act
        var result = item.TryRestore(SuspensionReason.MarketUnavailable, Now);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        item.SuspensionReasons.Should().BeEmpty();
        item.IsAvailable.Should().BeTrue();
        item.UpdatedAt.Should().BeNull();
    }

    [Fact]
    public void TryRestore_CalledTwiceWithSameReason_ShouldReturnFalseAndKeepFirstUpdatedAt()
    {
        // Arrange
        var item = SuspendedBuilder(SuspensionReason.MarketUnavailable).Build();
        item.TryRestore(SuspensionReason.MarketUnavailable, Now);

        // Act
        var result = item.TryRestore(SuspensionReason.MarketUnavailable, Now.AddMinutes(10));

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        item.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void TryRestore_AfterRestore_ShouldAllowSuspendingWithSameReasonAgain()
    {
        // Arrange
        var item = SuspendedBuilder(SuspensionReason.MarketUnavailable).Build();
        item.TryRestore(SuspensionReason.MarketUnavailable, Now);

        // Act
        var result = item.Suspend(SuspensionReason.MarketUnavailable, Now.AddMinutes(1));

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        item.IsAvailable.Should().BeFalse();
    }
}