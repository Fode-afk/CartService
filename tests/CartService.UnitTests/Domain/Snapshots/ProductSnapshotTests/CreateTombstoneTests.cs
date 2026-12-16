using CartService.Domain.Snapshots;
using FluentAssertions;
using FluentAssertions.Execution;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.UnitTests.Domain.Snapshots.ProductSnapshotTests;

public class CreateTombstoneTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 10, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateTombstone_ShouldReturnDeletedInvisibleSnapshotWithGivenIdentity()
    {
        // Arrange
        var productId = Guid.NewGuid();

        // Act
        var snapshot = ProductSnapshot.CreateTombstone(productId, At, version: 7);

        // Assert
        using var _ = new AssertionScope();
        snapshot.ProductId.Should().Be(productId);
        snapshot.VendorId.Should().BeEmpty();
        snapshot.IsDeleted.Should().BeTrue();
        snapshot.IsVisiblePublicly.Should().BeFalse();
        snapshot.UpdatedAt.Should().Be(At);
        snapshot.Version.Should().Be(7);
        snapshot.Markets.Should().BeEmpty();
    }

    [Fact]
    public void CreateTombstone_ShouldRejectAnyFurtherUpdates()
    {
        // Arrange
        var snapshot = ProductSnapshot.CreateTombstone(Guid.NewGuid(), At, version: 7);

        // Act
        var visibility = snapshot.TryApply(isVisiblePublicly: true, At, version: 100);
        var markets = snapshot.TryApply([Market.DE], At, version: 101);

        // Assert
        using var _ = new AssertionScope();
        visibility.Should().BeFalse();
        markets.Should().BeFalse();
        snapshot.IsDeleted.Should().BeTrue();
    }

    [Theory]
    [InlineData(7)] 
    [InlineData(3)]
    [InlineData(8)]
    public void CreateTombstone_ShouldIgnoreAnyFurtherDeleteEvents(long version)
    {
        // Arrange
        var snapshot = ProductSnapshot.CreateTombstone(Guid.NewGuid(), At, version: 7);

        // Act
        var result = snapshot.TryMarkDeleted(At.AddMinutes(1), version);

        // Assert
        using var _ = new AssertionScope();
        result.Should().BeFalse();
        snapshot.UpdatedAt.Should().Be(At);
        snapshot.Version.Should().Be(7);
    }
}