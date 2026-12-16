using CartService.Domain.Snapshots;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Snapshots.ProductVariantSnapshotTests;

public class ConstructorTests
{
    [Fact]
    public void Constructor_ShouldInitializeStateFromArguments()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();

        // Act
        var snapshot = new ProductVariantSnapshot(variantId, productId, version: 3);

        // Assert
        using var _ = new AssertionScope();
        snapshot.ProductVariantId.Should().Be(variantId);
        snapshot.ProductId.Should().Be(productId);
        snapshot.Version.Should().Be(3);
        snapshot.DeletedAt.Should().BeNull();
        snapshot.IsDeleted.Should().BeFalse();
    }
}