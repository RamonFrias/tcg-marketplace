using Inventory.Domain.References;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Persistence.Configurations;

/// <summary>Cópia local das lojas do Store. Os tamanhos acompanham os limites do Store, que é a origem dos dados.</summary>
internal sealed class KnownShopConfiguration : IEntityTypeConfiguration<KnownShop>
{
    public void Configure(EntityTypeBuilder<KnownShop> builder)
    {
        builder.ToTable("known_shops");
        builder.HasKey(shop => shop.ShopId);
        builder.Property(shop => shop.ShopId).ValueGeneratedNever();
        builder.Property(shop => shop.Slug).HasMaxLength(60);
        builder.Property(shop => shop.Name).HasMaxLength(120);
        builder.Property(shop => shop.City).HasMaxLength(100);
        builder.Property(shop => shop.State).HasMaxLength(2);
    }
}

/// <summary>Cópia local dos cards do Catalog. Os tamanhos acompanham os limites do Catalog, que é a origem dos dados.</summary>
internal sealed class KnownCardConfiguration : IEntityTypeConfiguration<KnownCard>
{
    public void Configure(EntityTypeBuilder<KnownCard> builder)
    {
        builder.ToTable("known_cards");
        builder.HasKey(card => card.CardId);
        builder.Property(card => card.CardId).ValueGeneratedNever();
        builder.Property(card => card.Game).HasMaxLength(20);
        builder.Property(card => card.SetCode).HasMaxLength(20);
        builder.Property(card => card.SetName).HasMaxLength(200);
        builder.Property(card => card.CollectorNumber).HasMaxLength(20);
        builder.Property(card => card.Name).HasMaxLength(200);
    }
}
