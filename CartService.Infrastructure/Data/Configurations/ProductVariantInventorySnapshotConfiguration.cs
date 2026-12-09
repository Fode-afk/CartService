using CartService.Domain.Snapshots;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Infrastructure.Data.Configurations;

internal sealed class ProductVariantInventorySnapshotConfiguration : IEntityTypeConfiguration<ProductVariantInventorySnapshot>
{
    public void Configure(EntityTypeBuilder<ProductVariantInventorySnapshot> builder)
    {
        builder.ToTable("ProductVariantInventorySnapshots", Schemas.CartWrite);

        builder.HasKey(x => x.ProductVariantId);

        builder.Property(x => x.AvailableQuantity)
            .HasConversion(
                quantity => quantity.Value,
                value => Quantity.Create(value).Value);

        builder.HasIndex(x => x.UpdatedAt).HasFilter("[IsDeleted] = 1");
        builder.HasQueryFilter(x => !x.IsDeleted);

        builder.Property(x => x.Version)
            .IsConcurrencyToken();
    }
}
