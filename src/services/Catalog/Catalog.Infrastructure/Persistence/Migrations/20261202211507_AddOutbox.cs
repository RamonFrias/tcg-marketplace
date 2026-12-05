using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    topic = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_occurred_at",
                schema: "catalog",
                table: "outbox_messages",
                column: "occurred_at",
                filter: "processed_at IS NULL");

            // Backfill: cards cadastrados antes do Outbox (seed de bancos já existentes) também viram CardRegistered,
            // senão o Inventory nunca os conheceria. Um event_id por card (gen_random_uuid na CTE roda por linha).
            // O JSON segue o contrato BuildingBlocks.Contracts.Catalog.CardRegistered em camelCase.
            migrationBuilder.Sql("""
                WITH pending AS (
                    SELECT gen_random_uuid() AS event_id, now() AS occurred_at, c.*
                    FROM catalog.cards c
                )
                INSERT INTO catalog.outbox_messages (id, type, topic, payload, occurred_at, attempts)
                SELECT event_id, 'CardRegistered', 'card-registered',
                       jsonb_build_object(
                           'eventId', event_id,
                           'occurredAt', occurred_at,
                           'cardId', id,
                           'game', game,
                           'setCode', set_code,
                           'setName', set_name,
                           'collectorNumber', collector_number,
                           'name', name,
                           'rarity', rarity,
                           'imageUrl', image_url),
                       occurred_at, 0
                FROM pending;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "catalog");
        }
    }
}
