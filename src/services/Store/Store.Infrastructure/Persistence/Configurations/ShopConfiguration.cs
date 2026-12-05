using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Store.Domain.Shops;

namespace Store.Infrastructure.Persistence.Configurations;

internal sealed class ShopConfiguration : IEntityTypeConfiguration<Shop>
{
    public void Configure(EntityTypeBuilder<Shop> builder)
    {
        builder.ToTable("shops");

        builder.HasKey(shop => shop.Id);
        builder.Property(shop => shop.Id)
            .HasConversion(id => id.Value, value => new ShopId(value))
            .ValueGeneratedNever();

        builder.Property(shop => shop.Name).HasMaxLength(Shop.MaxNameLength);

        // Value object gravado como texto. O valor do banco já passou pela validação na criação.
        builder.Property(shop => shop.Slug)
            .HasConversion(slug => slug.Value, value => Slug.Create(value).Value)
            .HasMaxLength(Slug.MaxLength);

        builder.Property(shop => shop.City).HasMaxLength(Shop.MaxCityLength);
        builder.Property(shop => shop.State).HasMaxLength(2).IsFixedLength();
        builder.Property(shop => shop.Description).HasMaxLength(Shop.MaxDescriptionLength);

        // "Minhas lojas" do lojista.
        builder.HasIndex(shop => shop.OwnerId);

        // Uma loja por endereço (slug): a checagem no handler evita o caso comum; o índice garante a regra.
        builder.HasIndex(shop => shop.Slug).IsUnique();
        builder.HasIndex(shop => new { shop.State, shop.City });

        builder.Ignore(shop => shop.DomainEvents);
    }
}
