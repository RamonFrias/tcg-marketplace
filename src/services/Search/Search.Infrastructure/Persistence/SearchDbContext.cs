using BuildingBlocks.Application;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Search.Domain.Cards;
using Search.Domain.Offers;

namespace Search.Infrastructure.Persistence;

/// <summary>
/// Banco do Search: a fonte da verdade do modelo de leitura. O índice do OpenSearch é derivado daqui e pode ser
/// apagado e refeito a qualquer momento.
/// </summary>
public sealed class SearchDbContext(DbContextOptions<SearchDbContext> options) : DbContext(options), IUnitOfWork
{
    public const string Schema = "search";

    public DbSet<CatalogCard> Cards => Set<CatalogCard>();

    public DbSet<Offer> Offers => Set<Offer>();

    public DbSet<ReindexRequest> ReindexRequests => Set<ReindexRequest>();

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("O registro mudou entre a leitura e a gravação.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new DuplicateKeyException("O banco recusou um registro com chave única duplicada.", ex);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SearchDbContext).Assembly);
    }
}

/// <summary>Pedido de reindexação de um card (tabela reindex_requests). Só existe na infraestrutura.</summary>
public sealed class ReindexRequest
{
    public Guid CardId { get; set; }

    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>Tentativas que falharam desde o último pedido.</summary>
    public int Attempts { get; set; }

    /// <summary>Antes disso o reindexador não tenta de novo. Nulo = pode tentar já.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    public string? LastError { get; set; }
}
