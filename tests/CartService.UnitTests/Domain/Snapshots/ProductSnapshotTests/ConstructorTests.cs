using CartService.Domain.Snapshots;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Snapshots.ProductSnapshotTests;

public class ConstructorTests
{
    [Fact]
    public void Constructor_ShouldInitializeStateFromArguments()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var vendorId = Guid.NewGuid();
        var updatedAt = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        // Act
        var snapshot = new ProductSnapshot(productId, vendorId, isVisiblePublicly: true, updatedAt, version: 3);

        // Assert
        using var _ = new AssertionScope();
        snapshot.ProductId.Should().Be(productId);
        snapshot.VendorId.Should().Be(vendorId);
        snapshot.IsVisiblePublicly.Should().BeTrue();
        snapshot.UpdatedAt.Should().Be(updatedAt);
        snapshot.Version.Should().Be(3);
        snapshot.Markets.Should().BeEmpty();
        snapshot.IsDeleted.Should().BeFalse();
    }
}