using Catalog.Domain.Cards;
using Catalog.Domain.Imports;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Catalog.Infrastructure.Persistence.Configurations;

internal sealed class CardImportConfiguration : IEntityTypeConfiguration<CardImport>
{
    public void Configure(EntityTypeBuilder<CardImport> builder)
    {
        builder.ToTable("card_imports");

        builder.HasKey(cardImport => cardImport.Id);
        builder.Property(cardImport => cardImport.Id)
            .HasConversion(id => id.Value, value => new CardImportId(value))
            .ValueGeneratedNever();

        builder.Property(cardImport => cardImport.Game).HasConversion<string>().HasMaxLength(20);
        builder.Property(cardImport => cardImport.SetCode).HasMaxLength(Card.MaxSetCodeLength);
        builder.Property(cardImport => cardImport.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(cardImport => cardImport.Error).HasMaxLength(CardImport.MaxErrorLength);

        // O timer procura as pendentes e as paradas pela ordem do pedido.
        builder.HasIndex(cardImport => new { cardImport.Status, cardImport.RequestedAt });

        // No máximo um pedido ativo por coleção: dois POSTs simultâneos não criam duas importações iguais.
        builder.HasIndex(cardImport => new { cardImport.Game, cardImport.SetCode })
            .IsUnique()
            .HasFilter("status IN ('Pending', 'Running')")
            .HasDatabaseName("ux_card_imports_active_set");

        builder.Ignore(cardImport => cardImport.DomainEvents);
    }
}
