using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Search.Infrastructure.Persistence;

/// <summary>
/// Usado só pelo `dotnet ef` para gerar migrations. Gerar não conecta no banco; aplicar usa a connection string
/// da variável ConnectionStrings__searchdb (a mesma que o Aspire injeta).
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<SearchDbContext>
{
    public SearchDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable($"ConnectionStrings__{DependencyInjection.ConnectionName}")
            ?? $"Host=localhost;Database={DependencyInjection.ConnectionName}";

        var options = new DbContextOptionsBuilder<SearchDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new SearchDbContext(options);
    }
}
