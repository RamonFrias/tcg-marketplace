using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Search.Domain.Cards;
using Search.Domain.Offers;

namespace Search.Infrastructure.Persistence;

internal sealed class CatalogCardConfiguration : IEntityTypeConfiguration<CatalogCard>
{
    public void Configure(EntityTypeBuilder<CatalogCard> builder)
    {
        builder.ToTable("cards");
        builder.HasKey(card => card.CardId);
        builder.Property(card => card.CardId).ValueGeneratedNever();
        builder.Property(card => card.Game).HasMaxLength(30);
        builder.Property(card => card.SetCode).HasMaxLength(20);
        builder.Property(card => card.SetName).HasMaxLength(200);
        builder.Property(card => card.CollectorNumber).HasMaxLength(20);
        builder.Property(card => card.Name).HasMaxLength(200);
        builder.Property(card => card.Rarity).HasMaxLength(50);
        builder.Property(card => card.ImageUrl).HasMaxLength(500);
    }
}

internal sealed class OfferConfiguration : IEntityTypeConfiguration<Offer>
{
    public void Configure(EntityTypeBuilder<Offer> builder)
    {
        builder.ToTable("offers");
        builder.HasKey(offer => offer.ListingId);
        builder.Property(offer => offer.ListingId).ValueGeneratedNever();
        builder.Property(offer => offer.Condition).HasMaxLength(10);
        builder.Property(offer => offer.Language).HasMaxLength(2).IsFixedLength();
        builder.Property(offer => offer.Edition).HasMaxLength(50);
        builder.Property(offer => offer.Price).HasPrecision(12, 2);

        // Duas entregas simultâneas da mesma oferta: a segunda acha a revisão mudada e volta para a fila.
        builder.Property(offer => offer.Revision).IsConcurrencyToken();

        // O reindexador lê as ofertas de um lote de cards.
        builder.HasIndex(offer => offer.CardId);
    }
}

internal sealed class ReindexRequestConfiguration : IEntityTypeConfiguration<ReindexRequest>
{
    public void Configure(EntityTypeBuilder<ReindexRequest> builder)
    {
        builder.ToTable("reindex_requests");
        builder.HasKey(request => request.CardId);
        builder.Property(request => request.CardId).ValueGeneratedNever();
        builder.Property(request => request.LastError).HasMaxLength(ReindexQueue.MaxErrorLength);
        builder.HasIndex(request => request.RequestedAt);
    }
}
