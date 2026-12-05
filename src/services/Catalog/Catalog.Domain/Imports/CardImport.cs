using BuildingBlocks.SharedKernel;
using Catalog.Domain.Cards;

namespace Catalog.Domain.Imports;

public readonly record struct CardImportId(Guid Value)
{
    public static CardImportId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}

public enum CardImportStatus
{
    /// <summary>Pedida; o timer ainda não pegou.</summary>
    Pending = 1,

    /// <summary>Em andamento. Se ficar parada além do limite (processo caiu), o timer pega de novo.</summary>
    Running = 2,

    Completed = 3,

    Failed = 4,
}

/// <summary>
/// Pedido de importação de uma coleção de uma fonte externa (Scryfall, pokemontcg.io). A importação roda fora da
/// requisição HTTP; este agregado guarda o estado e o resultado para o cliente consultar.
/// </summary>
public sealed class CardImport : AggregateRoot<CardImportId>
{
    public const int MaxErrorLength = 1000;

    private CardImport(CardImportId id, Game game, string setCode, DateTimeOffset requestedAt)
        : base(id)
    {
        Game = game;
        SetCode = setCode;
        Status = CardImportStatus.Pending;
        RequestedAt = requestedAt;
    }

    public Game Game { get; private set; }

    public string SetCode { get; private set; }

    public CardImportStatus Status { get; private set; }

    /// <summary>Cards novos cadastrados.</summary>
    public int Imported { get; private set; }

    /// <summary>Cards que já existiam no catálogo (mesmo jogo, coleção e número).</summary>
    public int Skipped { get; private set; }

    /// <summary>Cards que a fonte devolveu sem os dados mínimos do card canônico.</summary>
    public int Invalid { get; private set; }

    public string? Error { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    /// <summary>Último sinal de vida da execução (a cada lote gravado). Parada além do limite = o processo caiu.</summary>
    public DateTimeOffset? HeartbeatAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    public static Result<CardImport> Request(Game game, string? setCode, DateTimeOffset now)
    {
        if (!Enum.IsDefined(game))
        {
            return CardErrors.InvalidGame;
        }

        var code = setCode?.Trim().ToLowerInvariant() ?? string.Empty;
        if (code.Length == 0)
        {
            return CardErrors.SetCodeRequired;
        }

        if (code.Length > Card.MaxSetCodeLength)
        {
            return CardErrors.TooLong(nameof(SetCode), Card.MaxSetCodeLength);
        }

        return new CardImport(CardImportId.New(), game, code, now);
    }

    /// <summary>Começa (ou recomeça, se a tentativa anterior ficou parada) e zera os contadores.</summary>
    public Result Start(DateTimeOffset now)
    {
        if (Status is CardImportStatus.Completed or CardImportStatus.Failed)
        {
            return Result.Failure(CardImportErrors.AlreadyFinished);
        }

        Status = CardImportStatus.Running;
        StartedAt = now;
        HeartbeatAt = now;
        Imported = 0;
        Skipped = 0;
        Invalid = 0;
        return Result.Success();
    }

    /// <summary>Soma cards já gravados: quem chama conta o lote depois do SaveChanges, para a falha não contar o lote perdido.</summary>
    public void CountImported(int count = 1) => Imported += Math.Max(count, 0);

    public void Heartbeat(DateTimeOffset now) => HeartbeatAt = now;

    public void CountSkipped() => Skipped++;

    public void CountInvalid() => Invalid++;

    public Result Complete(DateTimeOffset now)
    {
        if (Status != CardImportStatus.Running)
        {
            return Result.Failure(CardImportErrors.NotRunning);
        }

        Status = CardImportStatus.Completed;
        FinishedAt = now;
        return Result.Success();
    }

    public Result Fail(string error, DateTimeOffset now)
    {
        if (Status != CardImportStatus.Running)
        {
            return Result.Failure(CardImportErrors.NotRunning);
        }

        var message = string.IsNullOrWhiteSpace(error) ? "Erro desconhecido." : error.Trim();
        Status = CardImportStatus.Failed;
        Error = message.Length <= MaxErrorLength ? message : message[..MaxErrorLength];
        FinishedAt = now;
        return Result.Success();
    }
}

public static class CardImportErrors
{
    public static readonly Error UnsupportedGame = Error.Validation(
        "CardImport.UnsupportedGame",
        "Importação disponível só para Magic (Scryfall) e Pokemon (pokemontcg.io); os outros jogos usam o seed.");

    public static readonly Error NotFound = Error.NotFound("CardImport.NotFound", "Importação não encontrada.");

    public static readonly Error AlreadyFinished =
        Error.Conflict("CardImport.AlreadyFinished", "A importação já terminou.");

    public static readonly Error NotRunning =
        Error.Conflict("CardImport.NotRunning", "A importação não está em andamento.");
}
