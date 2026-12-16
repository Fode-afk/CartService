using CartService.Tests.Common;
using FluentAssertions;

namespace CartService.UnitTests.Domain.Snapshots.ProductVariantInventorySnapshotTests;

public class InStockTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(100, true)]
    public void InStock_ShouldDependOnAvailableQuantity(int quantity, bool expected)
    {
        // Arrange
        var snapshot = new ProductVariantInventorySnapshotBuilder().WithQuantity(quantity).Build();

        // Act & Assert
        snapshot.InStock.Should().Be(expected);
    }
}