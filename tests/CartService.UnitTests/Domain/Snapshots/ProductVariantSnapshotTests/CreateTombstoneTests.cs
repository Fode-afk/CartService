using CartService.Domain.Snapshots;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Snapshots.ProductVariantSnapshotTests;

public class CreateTombstoneTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 10, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateTombstone_ShouldReturnDeletedSnapshotWithGivenIdentity()
    {
        // Arrange
        var variantId = Guid.NewGuid();

        // Act
        var snapshot = ProductVariantSnapshot.CreateTombstone(variantId, At, version: 7);

        // Assert
        using var _ = new AssertionScope();
        snapshot.ProductVariantId.Should().Be(variantId);
        snapshot.ProductId.Should().BeEmpty();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.DeletedAt.Should().Be(At);
        snapshot.Version.Should().Be(7);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(3)]
    [InlineData(8)]
    public void CreateTombstone_ShouldIgnoreAnyFurtherDeleteEvents(long version)
    {
        // Arrange
        var snapshot = ProductVariantSnapshot.CreateTombstone(Guid.NewGuid(), At, version: 7);

        // Act
        var result = snapshot.TryMarkDeleted(At.AddMinutes(1), version);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.DeletedAt.Should().Be(At);
        snapshot.Version.Should().Be(7);
    }
}