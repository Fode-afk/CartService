using CartService.Domain.Snapshots;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CartService.Infrastructure.Data.Configurations;

internal sealed class ProductVariantSnapshotConfiguration : IEntityTypeConfiguration<ProductVariantSnapshot>
{
    public void Configure(EntityTypeBuilder<ProductVariantSnapshot> builder)
    {
        builder.ToTable("ProductVariantSnapshots", Schemas.CartWrite);

        builder.HasKey(x => x.ProductVariantId);
        builder.HasIndex(x => x.ProductId);

        builder.HasIndex(x => x.DeletedAt)
            .HasFilter("[DeletedAt] IS NOT NULL");

        builder.HasQueryFilter(x => x.DeletedAt == null);

        builder.Property(x => x.Version)
            .IsConcurrencyToken();
    }
}
