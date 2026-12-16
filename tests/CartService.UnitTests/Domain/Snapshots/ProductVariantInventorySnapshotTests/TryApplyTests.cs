using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Snapshots.ProductVariantInventorySnapshotTests;

public class TryApplyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 13, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(10, 3)]
    [InlineData(3, 10)]
    public void TryApply_WhenVersionIsNewer_ShouldReturnTrueAndApplyChanges(int before, int after)
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().WithQuantity(before).WithVersion(5).Build();

        // Act
        var result = snapshot.TryApply(Qty.Of(after), Now, version: 6);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        snapshot.AvailableQuantity.Should().Be(Qty.Of(after));
        snapshot.UpdatedAt.Should().Be(Now);
        snapshot.Version.Should().Be(6);
    }

    [Fact]
    public void TryApply_WhenQuantityBecomesZero_ShouldMakeVariantOutOfStock()
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().WithQuantity(5).Build();

        // Act
        snapshot.TryApply(Qty.Zero, Now, snapshot.Version + 1);

        // Assert
        using var _ = new AssertionScope();
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        snapshot.InStock.Should().BeFalse();
    }

    [Fact]
    public void TryApply_WhenQuantityBecomesPositive_ShouldMakeVariantInStock()
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().WithQuantity(0).Build();

        // Act
        snapshot.TryApply(Qty.Of(3), Now, snapshot.Version + 1);

        // Assert
        snapshot.InStock.Should().BeTrue();
    }

    [Theory]
    [InlineData(5)]
    [InlineData(4)]
    [InlineData(0)]
    public void TryApply_WhenVersionIsNotNewer_ShouldReturnFalseAndNotChangeSnapshot(long version)
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().WithQuantity(10).WithVersion(5).Build();
        var updatedAtBefore = snapshot.UpdatedAt;

        // Act
        var result = snapshot.TryApply(Qty.Of(1), Now, version);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.AvailableQuantity.Should().Be(Qty.Of(10));
        snapshot.UpdatedAt.Should().Be(updatedAtBefore);
        snapshot.Version.Should().Be(5);
    }

    [Fact]
    public void TryApply_WhenSnapshotIsDeleted_ShouldReturnFalseEvenIfVersionIsNewer()
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().Deleted().Build();
        var versionBefore = snapshot.Version;

        // Act
        var result = snapshot.TryApply(Qty.Of(50), Now, versionBefore + 10);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        snapshot.InStock.Should().BeFalse();
        snapshot.Version.Should().Be(versionBefore);
    }
}