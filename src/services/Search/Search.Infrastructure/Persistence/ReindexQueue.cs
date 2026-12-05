using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Search.Application.Abstractions;

namespace Search.Infrastructure.Persistence;

/// <summary>
/// Fila de reindexação na tabela reindex_requests (uma linha por card).
/// - Pedir é um upsert atômico: com o pedido travado pelo reindexador, o INSERT espera; se o reindexador apagar a
///   linha ao terminar, o INSERT entra como pedido novo. Nenhuma mudança que chegue durante a reindexação se perde.
///   Pedido novo zera as tentativas: o estado mudou e pode ter corrigido o que o índice recusava.
/// - Processar trava um lote liberado com FOR UPDATE SKIP LOCKED (duas instâncias nunca pegam o mesmo card), chama o
///   trabalho, apaga os que deram certo e adia os que falharam com espera crescente (2 s, 4 s... até 5 min), na
///   mesma transação. Um documento que o OpenSearch recusa não trava a fila; com o OpenSearch fora, o lote inteiro
///   espera, em vez de falhar a cada 5 segundos.
/// </summary>
internal sealed partial class ReindexQueue(SearchDbContext db, TimeProvider clock, ILogger<ReindexQueue> logger) : IReindexQueue
{
    public const int MaxBackoffSeconds = 300;
    public const int MaxErrorLength = 2000;

    private const string Table = $"\"{SearchDbContext.Schema}\".\"reindex_requests\"";

    public Task RequestAsync(Guid cardId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {Table} (card_id, requested_at, attempts) VALUES ({{0}}, {{1}}, 0) " +
            "ON CONFLICT (card_id) DO UPDATE SET requested_at = EXCLUDED.requested_at, " +
            "attempts = 0, next_attempt_at = NULL, last_error = NULL",
            [cardId, clock.GetUtcNow()],
            cancellationToken);

    public Task RequestAllAsync(CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {Table} (card_id, requested_at, attempts) " +
            $"SELECT card_id, {{0}}, 0 FROM \"{SearchDbContext.Schema}\".\"cards\" " +
            "ON CONFLICT (card_id) DO UPDATE SET requested_at = EXCLUDED.requested_at, " +
            "attempts = 0, next_attempt_at = NULL, last_error = NULL",
            [clock.GetUtcNow()],
            cancellationToken);

    public async Task<int> ProcessAsync(int maxCards, ReindexWork index, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCards, 1);
        ArgumentNullException.ThrowIfNull(index);

        // A integração do Aspire liga o retry do Npgsql; transação aberta pelo código precisa rodar dentro da estratégia.
        // Se o commit falhar e a estratégia repetir, o trabalho roda de novo: indexar o mesmo documento é idempotente.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var now = clock.GetUtcNow();

            var cardIds = await db.Database
                .SqlQueryRaw<Guid>(
                    $"SELECT card_id AS \"Value\" FROM {Table} " +
                    "WHERE next_attempt_at IS NULL OR next_attempt_at <= {0} " +
                    "ORDER BY requested_at LIMIT {1} FOR UPDATE SKIP LOCKED",
                    now,
                    maxCards)
                .ToListAsync(cancellationToken);
            if (cardIds.Count == 0)
            {
                return 0;
            }

            IReadOnlyDictionary<Guid, string> failures;
            try
            {
                failures = await index(cardIds, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // OpenSearch fora (ou outro erro do lote): adia todos e relança para o runtime registrar.
                await PostponeAsync(cardIds.ToDictionary(id => id, _ => ex.Message), now, CancellationToken.None);
                await transaction.CommitAsync(CancellationToken.None);
                throw;
            }

            var done = cardIds.Where(id => !failures.ContainsKey(id)).ToArray();
            if (done.Length > 0)
            {
                await db.Database.ExecuteSqlRawAsync($"DELETE FROM {Table} WHERE card_id = ANY({{0}})", [done], cancellationToken);
            }

            await PostponeAsync(failures, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            foreach (var (cardId, error) in failures)
            {
                LogRejected(cardId, error);
            }

            return cardIds.Count;
        });
    }

    // Espera 2^tentativas segundos (a tentativa que acabou de falhar incluída), até MaxBackoffSeconds.
    private async Task PostponeAsync(IReadOnlyDictionary<Guid, string> failures, DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var (cardId, error) in failures)
        {
            var message = error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];
            await db.Database.ExecuteSqlRawAsync(
                $"UPDATE {Table} SET attempts = attempts + 1, last_error = {{2}}, " +
                "next_attempt_at = {1} + make_interval(secs => LEAST(power(2, LEAST(attempts + 1, 20)), {3})) " +
                "WHERE card_id = {0}",
                [cardId, now, message, MaxBackoffSeconds],
                cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "O índice recusou o documento do card {CardId}; nova tentativa com espera crescente: {Error}")]
    private partial void LogRejected(Guid cardId, string error);
}
