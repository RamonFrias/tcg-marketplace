using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Só dados: republica um CardRegistered para cada card já existente. Um consumidor novo (o Search, subscription
    /// "search") só recebe o que for publicado depois de a subscription existir; os cards que o Catalog publicou antes
    /// nunca chegariam até ele (ADR 0011). O Inventory recebe de novo e só atualiza a cópia que já tinha.
    /// Banco novo: roda antes do seed, não acha card nenhum, e o seed publica normalmente.
    /// </summary>
    public partial class RepublishCardsForSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Mesmo formato do backfill da AddOutbox: um event_id por card, JSON do contrato em camelCase.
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
            // Evento publicado não se despublica.
        }
    }
}
