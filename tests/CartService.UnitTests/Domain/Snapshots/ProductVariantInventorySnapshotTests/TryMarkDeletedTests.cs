using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Snapshots.ProductVariantInventorySnapshotTests;

public class TryMarkDeletedTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TryMarkDeleted_WithNewerVersion_ShouldReturnTrueAndMarkDeleted()
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().WithQuantity(10).WithVersion(5).Build();

        // Act
        var result = snapshot.TryMarkDeleted(Now, version: 6);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.Version.Should().Be(6);
    }

    [Fact]
    public void TryMarkDeleted_WithNewerVersion_ShouldResetQuantityToZeroAndMakeVariantOutOfStock()
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().WithQuantity(10).Build();

        // Act
        snapshot.TryMarkDeleted(Now, snapshot.Version + 1);

        // Assert
        using var _ = new AssertionScope();
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        snapshot.InStock.Should().BeFalse();
    }

    [Theory]
    [InlineData(5)]
    [InlineData(4)]
    public void TryMarkDeleted_WhenVersionIsNotNewer_ShouldReturnFalseAndNotChangeSnapshot(long version)
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().WithQuantity(10).WithVersion(5).Build();
        var updatedAtBefore = snapshot.UpdatedAt;

        // Act
        var result = snapshot.TryMarkDeleted(Now, version);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.IsDeleted.Should().BeFalse();
        snapshot.AvailableQuantity.Should().Be(Qty.Of(10));
        snapshot.UpdatedAt.Should().Be(updatedAtBefore);
        snapshot.Version.Should().Be(5);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-1)]
    public void TryMarkDeleted_WhenAlreadyDeleted_ShouldReturnFalseAndNotChangeSnapshot(long versionOffset)
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().Deleted().Build();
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
    public void TryMarkDeleted_ShouldBlockFurtherUpdates()
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().WithVersion(5).Build();
        snapshot.TryMarkDeleted(Now, version: 6);

        // Act
        var result = snapshot.TryApply(Qty.Of(20), Now, version: 7);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        snapshot.Version.Should().Be(6);
    }
}