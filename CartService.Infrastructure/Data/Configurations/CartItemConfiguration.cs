using CartService.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Infrastructure.Data.Configurations;

public sealed class CartItemConfiguration : IEntityTypeConfiguration<CartItem>
{
    public void Configure(EntityTypeBuilder<CartItem> builder)
    {
        builder.ToTable("CartItems", Schemas.CartWrite);

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Quantity)
            .HasConversion(
                quantity => quantity.Value,
                value => Quantity.Create(value).Value);

        builder.Property(x => x.AddedAt)
            .IsRequired();

        builder.PrimitiveCollection(x => x.SuspensionReasons)
            .HasField("_suspensionReasons")
            .ElementType()
            .HasConversion<string>()
            .HasMaxLength(100);

        builder.HasIndex(x => x.ProductId);
        builder.HasIndex(x => x.VariantId);
        builder.HasIndex(x => x.VendorId);
    }
}
