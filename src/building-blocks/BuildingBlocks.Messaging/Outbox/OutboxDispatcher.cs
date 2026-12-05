using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Messaging.Outbox;

/// <summary>
/// Lê até <see cref="BatchSize"/> mensagens pendentes e já liberadas para nova tentativa, com <c>FOR UPDATE SKIP LOCKED</c>
/// (duas instâncias do serviço nunca pegam a mesma mensagem), envia ao Service Bus e grava o resultado na mesma transação.
/// Entrega pelo menos uma vez: se o processo cair depois do envio e antes do commit, a mensagem sai de novo e
/// o consumidor descarta a repetida pelo Inbox.
/// </summary>
public sealed partial class OutboxDispatcher<TContext>(
    TContext db,
    IOutboxTransport transport,
    TimeProvider clock,
    ILogger<OutboxDispatcher<TContext>> logger) : IOutboxDispatcher
    where TContext : DbContext
{
    public const int BatchSize = 50;

    public async Task<int> DispatchAsync(CancellationToken cancellationToken)
    {
        var sql = PendingMessagesSql();

        // A integração do Aspire liga o retry do Npgsql; transação aberta pelo código precisa rodar dentro da estratégia.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var now = clock.GetUtcNow();
            var batch = await db.Set<OutboxMessage>().FromSqlRaw(sql, now).ToListAsync(cancellationToken);
            if (batch.Count == 0)
            {
                return 0;
            }

            int published;
            try
            {
                published = await OutboxBatch.PublishAsync(batch, transport, now, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Host desligando no meio do lote: grava as que já saíram, para não serem reenviadas à toa.
                await db.SaveChangesAsync(CancellationToken.None);
                await transaction.CommitAsync(CancellationToken.None);
                throw;
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            foreach (var failed in batch.Where(message => message.ProcessedAt is null))
            {
                if (failed.HasGivenUp)
                {
                    LogGaveUp(failed.Id, failed.Type, failed.Attempts, failed.LastError);
                }
                else
                {
                    LogPublishFailed(failed.Id, failed.Type, failed.Attempts, failed.NextAttemptAt, failed.LastError);
                }
            }

            db.ChangeTracker.Clear();
            return published;
        });
    }

    // Nomes de tabela e colunas vêm do modelo do EF (schema do serviço, snake_case); nada vem de entrada externa.
    // O horário atual entra como parâmetro ({0}), não concatenado.
    private string PendingMessagesSql()
    {
        var entity = db.Model.FindEntityType(typeof(OutboxMessage))
            ?? throw new InvalidOperationException($"{typeof(TContext).Name} não mapeia o Outbox (chame modelBuilder.ApplyOutbox()).");
        var table = $"\"{entity.GetSchema()}\".\"{entity.GetTableName()}\"";
        string Column(string property) => $"\"{entity.FindProperty(property)!.GetColumnName()}\"";
        var nextAttempt = Column(nameof(OutboxMessage.NextAttemptAt));

        return $"SELECT * FROM {table} " +
            $"WHERE {Column(nameof(OutboxMessage.ProcessedAt))} IS NULL " +
            $"AND {Column(nameof(OutboxMessage.Attempts))} < {OutboxMessage.MaxAttempts} " +
            $"AND ({nextAttempt} IS NULL OR {nextAttempt} <= {{0}}) " +
            $"ORDER BY {Column(nameof(OutboxMessage.OccurredAt))} " +
            $"LIMIT {BatchSize} FOR UPDATE SKIP LOCKED";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao publicar o evento {EventId} ({EventType}), tentativa {Attempts}; próxima em {NextAttemptAt}: {Error}")]
    private partial void LogPublishFailed(Guid eventId, string eventType, int attempts, DateTimeOffset? nextAttemptAt, string? error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Evento {EventId} ({EventType}) desistiu depois de {Attempts} tentativas e ficou no Outbox para análise: {Error}")]
    private partial void LogGaveUp(Guid eventId, string eventType, int attempts, string? error);
}
