using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddListingRevisionAndOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A concorrência otimista sai da coluna de sistema xmin (que não é criada nem apagada: o EF só deixa de
            // usá-la) e passa para a revisão, que também vai no ListingUpdated. Ofertas existentes começam na revisão 1.
            migrationBuilder.AddColumn<int>(
                name: "revision",
                schema: "inventory",
                table: "listings",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    topic = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_occurred_at",
                schema: "inventory",
                table: "outbox_messages",
                column: "occurred_at",
                filter: "processed_at IS NULL");

            // Backfill: ofertas criadas antes do Outbox também viram ListingUpdated, senão o Search nunca as veria.
            // Um event_id por oferta (gen_random_uuid na CTE roda por linha). O JSON segue o contrato
            // BuildingBlocks.Contracts.Inventory.ListingUpdated em camelCase; a condição vai pela sigla.
            migrationBuilder.Sql("""
                WITH pending AS (
                    SELECT gen_random_uuid() AS event_id, now() AS occurred_at, l.*
                    FROM inventory.listings l
                )
                INSERT INTO inventory.outbox_messages (id, type, topic, payload, occurred_at, attempts)
                SELECT event_id, 'ListingUpdated', 'listing-updated',
                       jsonb_build_object(
                           'eventId', event_id,
                           'occurredAt', occurred_at,
                           'listingId', id,
                           'shopId', shop_id,
                           'cardId', card_id,
                           'condition', CASE condition
                               WHEN 'NearMint' THEN 'NM'
                               WHEN 'LightlyPlayed' THEN 'LP'
                               WHEN 'ModeratelyPlayed' THEN 'MP'
                               WHEN 'HeavilyPlayed' THEN 'HP'
                               WHEN 'Damaged' THEN 'DMG'
                           END,
                           'language', language,
                           'isFoil', is_foil,
                           'edition', edition,
                           'price', price_amount,
                           'currency', price_currency,
                           'quantity', quantity,
                           'revision', revision),
                       occurred_at, 0
                FROM pending;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "inventory");

            migrationBuilder.DropColumn(
                name: "revision",
                schema: "inventory",
                table: "listings");
        }
    }
}
