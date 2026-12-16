using CartService.Domain.Snapshots;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Snapshots.ProductVariantInventorySnapshotTests;

public class CreateTombstoneTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 10, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateTombstone_ShouldReturnDeletedOutOfStockSnapshotWithGivenIdentity()
    {
        // Arrange
        var variantId = Guid.NewGuid();

        // Act
        var snapshot = ProductVariantInventorySnapshot.CreateTombstone(variantId, At, version: 7);

        // Assert
        using var _ = new AssertionScope();
        snapshot.ProductVariantId.Should().Be(variantId);
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        snapshot.InStock.Should().BeFalse();
        snapshot.UpdatedAt.Should().Be(At);
        snapshot.Version.Should().Be(7);
    }

    [Fact]
    public void CreateTombstone_ShouldRejectAnyFurtherUpdates()
    {
        // Arrange
        var snapshot = ProductVariantInventorySnapshot.CreateTombstone(Guid.NewGuid(), At, version: 7);

        // Act
        var result = snapshot.TryApply(Qty.Of(10), At, version: 100);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.AvailableQuantity.Should().Be(Qty.Zero);
        snapshot.IsDeleted.Should().BeTrue();
    }

    [Theory]
    [InlineData(7)]
    [InlineData(3)]
    [InlineData(8)]
    public void CreateTombstone_ShouldIgnoreAnyFurtherDeleteEvents(long version)
    {
        // Arrange
        var snapshot = ProductVariantInventorySnapshot.CreateTombstone(Guid.NewGuid(), At, version: 7);

        // Act
        var result = snapshot.TryMarkDeleted(At.AddMinutes(1), version);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.UpdatedAt.Should().Be(At);
        snapshot.Version.Should().Be(7);
    }
}