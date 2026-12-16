using CartService.Tests.Common;
using FluentAssertions;
using FluentAssertions.Execution;

namespace CartService.UnitTests.Domain.Snapshots.ProductVariantSnapshotTests;

public class TryMarkDeletedTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TryMarkDeleted_WithNewerVersion_ShouldReturnTrueAndMarkDeleted()
    {
        // Arrange
        var snapshot = new ProductVariantSnapshotBuilder().WithVersion(5).Build();

        // Act
        var result = snapshot.TryMarkDeleted(Now, version: 6);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeTrue();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.DeletedAt.Should().Be(Now);
        snapshot.Version.Should().Be(6);
    }

    [Fact]
    public void TryMarkDeleted_ShouldKeepIdentity()
    {
        // Arrange
        var variantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var snapshot = new ProductVariantSnapshotBuilder()
            .WithVariantId(variantId)
            .WithProductId(productId)
            .Build();

        // Act
        snapshot.TryMarkDeleted(Now, snapshot.Version + 1);

        // Assert
        using var _ = new AssertionScope();
        snapshot.ProductVariantId.Should().Be(variantId);
        snapshot.ProductId.Should().Be(productId);
    }

    [Theory]
    [InlineData(5)] 
    [InlineData(4)]
    [InlineData(0)]
    public void TryMarkDeleted_WhenVersionIsNotNewer_ShouldReturnFalseAndNotChangeSnapshot(long version)
    {
        // Arrange
        var snapshot = new ProductVariantSnapshotBuilder().WithVersion(5).Build();

        // Act
        var result = snapshot.TryMarkDeleted(Now, version);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.IsDeleted.Should().BeFalse();
        snapshot.DeletedAt.Should().BeNull();
        snapshot.Version.Should().Be(5);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-1)]
    public void TryMarkDeleted_WhenAlreadyDeleted_ShouldReturnFalseAndNotChangeSnapshot(long versionOffset)
    {
        // Arrange
        var deletedAt = Now.AddHours(-1);
        var snapshot = new ProductVariantSnapshotBuilder().DeletedAt(deletedAt).Build();
        var versionBefore = snapshot.Version;

        // Act
        var result = snapshot.TryMarkDeleted(Now, versionBefore + versionOffset);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.DeletedAt.Should().Be(deletedAt);
        snapshot.Version.Should().Be(versionBefore);
    }
}