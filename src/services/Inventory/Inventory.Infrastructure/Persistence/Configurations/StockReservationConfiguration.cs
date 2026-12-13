using Inventory.Domain.Reservations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Persistence.Configurations;

internal sealed class StockReservationConfiguration : IEntityTypeConfiguration<StockReservation>
{
    public void Configure(EntityTypeBuilder<StockReservation> builder)
    {
        builder.ToTable("stock_reservations");

        // O id é o do pedido: a chave primária garante uma reserva por pedido.
        builder.HasKey(reservation => reservation.Id);
        builder.Property(reservation => reservation.Id)
            .HasConversion(id => id.Value, value => new ReservationId(value))
            .ValueGeneratedNever();

        builder.Property(reservation => reservation.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(reservation => reservation.RejectionReason).HasMaxLength(StockReservation.MaxReasonLength);

        // O timer de vencimento e o cancelamento do pedido podem fechar a mesma reserva ao mesmo tempo.
        builder.Property(reservation => reservation.Revision).IsConcurrencyToken();

        builder.OwnsMany(reservation => reservation.Lines, line =>
        {
            line.ToTable("stock_reservation_lines");
            line.WithOwner().HasForeignKey("reservation_id");
            line.HasKey("reservation_id", nameof(ReservationLine.ListingId));
            line.Property(l => l.ListingId).ValueGeneratedNever();
        });
        builder.Navigation(reservation => reservation.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);

        // Busca do timer: ativas com prazo vencido.
        builder.HasIndex(reservation => new { reservation.Status, reservation.ExpiresAt });
        builder.Ignore(reservation => reservation.OrderId);
        builder.Ignore(reservation => reservation.DomainEvents);
    }
}
