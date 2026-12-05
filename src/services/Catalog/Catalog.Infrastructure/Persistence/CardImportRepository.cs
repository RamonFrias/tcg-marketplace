using Catalog.Application.Abstractions;
using Catalog.Domain.Cards;
using Catalog.Domain.Imports;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

internal sealed class CardImportRepository(CatalogDbContext db) : ICardImportRepository
{
    private const string Table = $"\"{CatalogDbContext.Schema}\".\"card_imports\"";

    public void Add(CardImport cardImport) => db.CardImports.Add(cardImport);

    public Task<CardImport?> FindAsync(CardImportId id, CancellationToken cancellationToken) =>
        db.CardImports.AsNoTracking().FirstOrDefaultAsync(cardImport => cardImport.Id == id, cancellationToken);

    public Task<CardImport?> FindActiveAsync(Game game, string setCode, CancellationToken cancellationToken) =>
        db.CardImports.AsNoTracking().FirstOrDefaultAsync(
            cardImport => cardImport.Game == game
                && cardImport.SetCode == setCode
                && (cardImport.Status == CardImportStatus.Pending || cardImport.Status == CardImportStatus.Running),
            cancellationToken);

    /// <summary>
    /// Um UPDATE só marca a importação como em andamento e devolve o id: com FOR UPDATE SKIP LOCKED na subconsulta, duas
    /// instâncias do timer nunca pegam a mesma. O agregado é lido depois, rastreado, para o handler continuar.
    /// </summary>
    public async Task<CardImport?> ClaimNextAsync(DateTimeOffset now, DateTimeOffset staleBefore, CancellationToken cancellationToken)
    {
        var ids = await db.Database
            .SqlQueryRaw<Guid>(
                $"UPDATE {Table} SET status = 'Running', started_at = {{0}}, heartbeat_at = {{0}} " +
                $"WHERE id = (SELECT id FROM {Table} " +
                "WHERE status = 'Pending' OR (status = 'Running' AND COALESCE(heartbeat_at, started_at) < {1}) " +
                "ORDER BY requested_at LIMIT 1 FOR UPDATE SKIP LOCKED) " +
                "RETURNING id AS \"Value\"",
                now,
                staleBefore)
            .ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            return null;
        }

        var id = new CardImportId(ids[0]);
        return await db.CardImports.FirstAsync(cardImport => cardImport.Id == id, cancellationToken);
    }

    public Task SaveFailureAsync(CardImport cardImport, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cardImport);
        return db.CardImports
            .Where(row => row.Id == cardImport.Id)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, cardImport.Status)
                    .SetProperty(row => row.Error, cardImport.Error)
                    .SetProperty(row => row.FinishedAt, cardImport.FinishedAt)
                    .SetProperty(row => row.Imported, cardImport.Imported)
                    .SetProperty(row => row.Skipped, cardImport.Skipped)
                    .SetProperty(row => row.Invalid, cardImport.Invalid),
                cancellationToken);
    }
}
