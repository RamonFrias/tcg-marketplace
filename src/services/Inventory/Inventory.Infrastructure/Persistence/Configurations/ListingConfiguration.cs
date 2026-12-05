using Inventory.Domain.Listings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Persistence.Configurations;

internal sealed class ListingConfiguration : IEntityTypeConfiguration<Listing>
{
    public void Configure(EntityTypeBuilder<Listing> builder)
    {
        builder.ToTable("listings");

        builder.HasKey(listing => listing.Id);
        builder.Property(listing => listing.Id)
            .HasConversion(id => id.Value, value => new ListingId(value))
            .ValueGeneratedNever();

        builder.Property(listing => listing.Condition).HasConversion<string>().HasMaxLength(20);
        builder.Property(listing => listing.Language).HasMaxLength(2).IsFixedLength();
        builder.Property(listing => listing.Edition).HasMaxLength(Listing.MaxEditionLength);

        // Money é value object: vira duas colunas na própria tabela (tipo complexo do EF Core).
        builder.ComplexProperty(listing => listing.Price, price =>
        {
            price.Property(money => money.Amount).HasColumnName("price_amount").HasPrecision(12, 2);
            price.Property(money => money.Currency).HasColumnName("price_currency").HasMaxLength(3).IsFixedLength();
        });

        // Concorrência otimista (ADR 0011): o UPDATE leva WHERE revision = <a lida>; se outra alteração avançou a
        // revisão desde a leitura, o UPDATE não acha a linha e o EF lança DbUpdateConcurrencyException.
        builder.Property(listing => listing.Revision).IsConcurrencyToken();

        // Uma oferta por variante na loja: a mesma combinação vira ajuste de estoque, não oferta nova.
        // NULLS NOT DISTINCT: duas ofertas sem edição também colidem.
        builder.HasIndex(listing => new
        {
            listing.ShopId,
            listing.CardId,
            listing.Condition,
            listing.Language,
            listing.IsFoil,
            listing.Edition,
        })
            .IsUnique()
            .AreNullsDistinct(false);

        builder.HasIndex(listing => listing.CardId);

        builder.Ignore(listing => listing.DomainEvents);
    }
}
