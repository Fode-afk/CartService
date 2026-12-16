using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Snapshots.ProductSnapshotTests;

public class TryMarkDeletedTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TryMarkDeleted_WithNewerVersion_ShouldReturnTrueAndMarkDeleted()
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().Visible(true).WithVersion(5).Build();

        // Act
        var result = snapshot.TryMarkDeleted(Now, version: 6);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.Version.Should().Be(6);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(4)]
    public void TryMarkDeleted_WhenVersionIsNotNewer_ShouldReturnFalseAndNotChangeSnapshot(long version)
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().Visible(true).WithVersion(5).Build();
        var updatedAtBefore = snapshot.UpdatedAt;

        // Act
        var result = snapshot.TryMarkDeleted(Now, version);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.IsDeleted.Should().BeFalse();
        snapshot.IsVisiblePublicly.Should().BeTrue();
        snapshot.UpdatedAt.Should().Be(updatedAtBefore);
        snapshot.Version.Should().Be(5);
    }

    [Fact]
    public void TryMarkDeleted_ShouldKeepMarketsAndVendor()
    {
        // Arrange
        var vendorId = Guid.NewGuid();
        var snapshot = new ProductSnapshotBuilder().WithVendorId(vendorId).WithMarkets(Market.DE).Build();

        // Act
        snapshot.TryMarkDeleted(Now, snapshot.Version + 1);

        // Assert
        using var _ = new AssertionScope();
        snapshot.Markets.Should().Equal(Market.DE);
        snapshot.VendorId.Should().Be(vendorId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-1)]
    public void TryMarkDeleted_WhenAlreadyDeleted_ShouldReturnFalseAndNotChangeSnapshot(long versionOffset)
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().Deleted().Build();
        var versionBefore = snapshot.Version;
        var updatedAtBefore = snapshot.UpdatedAt;

        // Act
        var result = snapshot.TryMarkDeleted(Now, versionBefore + versionOffset);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.Version.Should().Be(versionBefore);
        snapshot.UpdatedAt.Should().Be(updatedAtBefore);
    }

    [Fact]
    public void TryMarkDeleted_ShouldBlockAllFurtherUpdates()
    {
        // Arrange
        var snapshot = new ProductSnapshotBuilder().WithVersion(5).Build();
        snapshot.TryMarkDeleted(Now, version: 6);

        // Act
        var visibility = snapshot.TryApply(isVisiblePublicly: true, Now, version: 7);
        var markets = snapshot.TryApply([Market.DE], Now, version: 8);

        // Assert
        using var _ = new AssertionScope();
        visibility.Should().BeFalse();
        markets.Should().BeFalse();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.Version.Should().Be(6);
    }
}