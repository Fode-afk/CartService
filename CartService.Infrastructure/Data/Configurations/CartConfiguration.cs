using CartService.Domain.Models;
using CartService.Infrastructure.Data.Converters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Infrastructure.Data.Configurations;

public sealed class CartConfiguration : IEntityTypeConfiguration<Cart>
{
    public void Configure(EntityTypeBuilder<Cart> builder)
    {
        builder.ToTable("Carts", Schemas.CartWrite);

        builder.HasKey(x => x.Id);

        builder.HasIndex(x => x.BuyerId).IsUnique();

        builder.Property(x => x.IsAnonymous).IsRequired();

        builder.Property(x => x.CreatedAt).IsRequired();

        builder.Property(p => p.Market)
            .HasMaxLength(Market.CodeLength)
            .HasConversion(new MarketConverter());

        builder.HasMany(x => x.Items)
            .WithOne()
            .HasForeignKey("CartId")
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Items)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Property(c => c.RowVersion)
          .IsRowVersion()
          .IsConcurrencyToken();
    }
}
