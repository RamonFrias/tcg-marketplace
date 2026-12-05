using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Catalog.Application.Abstractions;
using Catalog.Application.IntegrationEvents;
using Catalog.Domain.Cards;
using Catalog.Domain.Imports;

namespace Catalog.Application.UseCases.Imports;

/// <summary>Roda a próxima importação pendente. Chamado pelo timer; devolve se havia uma para rodar.</summary>
public sealed record RunNextCardImportCommand : ICommand<bool>
{
    /// <summary>Cards gravados por SaveChanges: uma falha no meio não perde o que já entrou.</summary>
    public const int BatchSize = 100;

    /// <summary>
    /// Em andamento sem sinal de vida há mais que isso = o processo caiu; outra execução recomeça (zerando os
    /// contadores: o que a tentativa anterior gravou aparece como ignorado). O sinal de vida é renovado a cada lote.
    /// </summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);
}

/// <summary>
/// Só cadastra cards novos: o que já existe (mesmo jogo, coleção e número) é contado como ignorado e não muda.
/// Card que a fonte devolve sem os dados mínimos é contado como inválido. Cada card novo publica CardRegistered
/// pelo Outbox, no mesmo SaveChanges, como no cadastro manual.
/// Cada chamada deve usar uma unidade de trabalho nova (um escopo de DI por importação): depois de uma falha, o lote
/// descartado continua rastreado e não pode vazar para a importação seguinte.
/// </summary>
public sealed class RunNextCardImportHandler(
    IEnumerable<ICardSource> sources,
    ICardImportRepository imports,
    ICardRepository cards,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RunNextCardImportCommand, bool>
{
    public async Task<Result<bool>> Handle(RunNextCardImportCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var cardImport = await imports.ClaimNextAsync(now, now - RunNextCardImportCommand.StaleAfter, cancellationToken);
        if (cardImport is null)
        {
            return false;
        }

        var started = cardImport.Start(now);
        if (started.IsFailure)
        {
            return started.Error;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        try
        {
            var source = sources.FirstOrDefault(s => s.Game == cardImport.Game)
                ?? throw new CardSourceException(CardImportErrors.UnsupportedGame.Message);
            await ImportAsync(cardImport, source, cancellationToken);
            cardImport.Complete(clock.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // O que já foi gravado fica (a próxima importação da coleção pula); o lote que falhou é descartado.
            // Se só a gravação do estado concluído falhou, todos os cards já estão gravados: Fail recusa (não está mais
            // em andamento) e o estado concluído é gravado como está.
            cardImport.Fail(ex.Message, clock.GetUtcNow());
            await imports.SaveFailureAsync(cardImport, CancellationToken.None);
        }

        return true;
    }

    private async Task ImportAsync(CardImport cardImport, ICardSource source, CancellationToken cancellationToken)
    {
        var existing = new HashSet<string>(
            await cards.GetCollectorNumbersAsync(cardImport.Game, cardImport.SetCode, cancellationToken),
            StringComparer.Ordinal);
        var pending = 0;

        await foreach (var imported in source.GetSetAsync(cardImport.SetCode, cancellationToken))
        {
            var now = clock.GetUtcNow();

            // A coleção é sempre a pedida: é por ela que a próxima importação acha o que já existe.
            var created = Card.Create(
                cardImport.Game,
                cardImport.SetCode,
                imported.SetName,
                imported.CollectorNumber,
                imported.Name,
                imported.Rarity,
                imported.ImageUrl,
                now);
            if (created.IsFailure)
            {
                cardImport.CountInvalid();
                continue;
            }

            var card = created.Value;
            if (!existing.Add(card.CollectorNumber))
            {
                cardImport.CountSkipped();
                continue;
            }

            cards.Add(card);
            publisher.Publish(CardIntegrationEvents.Registered(card, now));

            if (++pending == RunNextCardImportCommand.BatchSize)
            {
                await SaveBatchAsync(cardImport, pending, cancellationToken);
                pending = 0;
            }
        }

        // O último lote é gravado antes de concluir: se esta gravação falhar, a importação ainda pode ser marcada como falha.
        if (pending > 0)
        {
            await SaveBatchAsync(cardImport, pending, cancellationToken);
        }
    }

    // Grava o lote com o sinal de vida e só então conta os cards: uma falha aqui não conta o lote perdido.
    private async Task SaveBatchAsync(CardImport cardImport, int count, CancellationToken cancellationToken)
    {
        cardImport.Heartbeat(clock.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        cardImport.CountImported(count);
    }
}
