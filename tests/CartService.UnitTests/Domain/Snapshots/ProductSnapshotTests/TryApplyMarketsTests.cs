using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Snapshots.ProductSnapshotTests;

public class TryApplyMarketsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TryApply_WithNewerVersion_ShouldReturnTrueAndReplaceMarkets()
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().WithMarkets(Market.DE).WithVersion(5).Build();
        var versionBefore = snapshot.Version;

        // Act
        var result = snapshot.TryApply([Market.BY, Market.FR], Now, versionBefore + 1);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        snapshot.Markets.Should().BeEquivalentTo([Market.BY, Market.FR]);
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.Version.Should().Be(versionBefore + 1);
    }

    [Fact]
    public void TryApply_WithEmptyMarkets_ShouldClearMarkets()
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().WithMarkets(Market.DE).Build();

        // Act
        var result = snapshot.TryApply([], Now, snapshot.Version + 1);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        snapshot.Markets.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)] 
    [InlineData(-1)]
    public void TryApply_WhenVersionIsNotNewer_ShouldReturnFalseAndNotChangeSnapshot(long versionOffset)
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().WithMarkets(Market.DE).Build();
        var versionBefore = snapshot.Version;
        var updatedAtBefore = snapshot.UpdatedAt;

        // Act
        var result = snapshot.TryApply([Market.BY], Now, versionBefore + versionOffset);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.Markets.Should().Equal(Market.DE);
        snapshot.UpdatedAt.Should().Be(updatedAtBefore);
        snapshot.Version.Should().Be(versionBefore);
    }

    [Fact]
    public void TryApply_WhenSnapshotIsDeleted_ShouldReturnFalseEvenIfVersionIsNewer()
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().Deleted().Build();
        var versionBefore = snapshot.Version;

        // Act
        var result = snapshot.TryApply([Market.DE], Now, versionBefore + 10);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.Markets.Should().BeEmpty();
        snapshot.Version.Should().Be(versionBefore);
    }

    [Fact]
    public void TryApply_ShouldNotChangeVisibility()
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().Visible(true).Build();

        // Act
        snapshot.TryApply([Market.DE], Now, snapshot.Version + 1);

        // Assert
        snapshot.IsVisiblePublicly.Should().BeTrue();
    }

    [Fact]
    public void TryApply_WhenVisibilityAndMarketsEventsAreApplied_ShouldShareSingleVersionSequence()
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().WithVersion(5).Build();

        // Act
        var visibility = snapshot.TryApply(isVisiblePublicly: false, Now, version: 7);
        var markets = snapshot.TryApply([Market.DE], Now, version: 6);

        // Assert
        using var _ = new AssertionScope();
        visibility.Should().BeTrue();
        markets.Should().BeFalse();
        snapshot.Markets.Should().BeEmpty();
    }

    [Fact]
    public void TryApply_WhenSourceListIsModifiedAfterwards_ShouldNotAffectSnapshot()
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().Build();
        var markets = new List<Market> { Market.DE };

        // Act
        snapshot.TryApply(markets, Now, snapshot.Version + 1);
        markets.Add(Market.BY);
        markets.Remove(Market.DE);

        // Assert
        snapshot.Markets.Should().Equal(Market.DE);
    }
}