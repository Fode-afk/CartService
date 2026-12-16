using CartService.Domain.Snapshots;
using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Snapshots.ProductVariantInventorySnapshotTests;

public class ConstructorTests
{
    [Fact]
    public void Constructor_ShouldInitializeStateFromArguments()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var updatedAt = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        // Act
        var snapshot = new ProductVariantInventorySnapshot(variantId, Qty.Of(4), updatedAt, version: 3);

        // Assert
        using var _ = new AssertionScope();
        snapshot.ProductVariantId.Should().Be(variantId);
        snapshot.AvailableQuantity.Should().Be(Qty.Of(4));
        snapshot.UpdatedAt.Should().Be(updatedAt);
        snapshot.Version.Should().Be(3);
        snapshot.IsDeleted.Should().BeFalse();
    }
}