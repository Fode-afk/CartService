using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Snapshots.ProductSnapshotTests;

public class TryApplyVisibilityTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 13, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TryApply_WhenVersionIsNewer_ShouldReturnTrueAndApplyChanges(bool before, bool after)
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().Visible(before).WithVersion(5).Build();

        // Act
        var result = snapshot.TryApply(after, Now, version: 6);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        snapshot.IsVisiblePublicly.Should().Be(after);
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.Version.Should().Be(6);
    }

    [Theory]
    [InlineData(5)] 
    [InlineData(4)]
    [InlineData(0)]
    public void TryApply_WhenVersionIsNotNewer_ShouldReturnFalseAndNotChangeSnapshot(long version)
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().Visible(true).WithVersion(5).Build();
        var updatedAtBefore = snapshot.UpdatedAt;

        // Act
        var result = snapshot.TryApply(isVisiblePublicly: false, Now, version);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.IsVisiblePublicly.Should().BeTrue();
        snapshot.UpdatedAt.Should().Be(updatedAtBefore);
        snapshot.Version.Should().Be(5);
    }

    [Fact]
    public void TryApply_WhenSnapshotIsDeleted_ShouldReturnFalseEvenIfVersionIsNewer()
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().Deleted().Build();
        var versionBefore = snapshot.Version;

        // Act
        var result = snapshot.TryApply(isVisiblePublicly: true, Now, versionBefore + 10);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.Version.Should().Be(versionBefore);
    }

    [Fact]
    public void TryApply_ShouldNotChangeMarkets()
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().WithMarkets(Market.DE, Market.FR).Build();

        // Act
        snapshot.TryApply(isVisiblePublicly: false, Now, snapshot.Version + 1);

        // Assert
        snapshot.Markets.Should().Equal(Market.DE, Market.FR);
    }
}
