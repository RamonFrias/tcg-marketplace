using BuildingBlocks.Application;
using BuildingBlocks.Security;
using Identity.Application.Abstractions;
using Identity.Domain.Users;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Infrastructure;

public static partial class DependencyInjection
{
    /// <summary>Nome do banco no AppHost (postgres.AddDatabase("identitydb")) e da connection string injetada.</summary>
    public const string ConnectionName = "identitydb";

    public const string AdminEmailConfigKey = "Identity:AdminEmail";
    public const string AdminPasswordConfigKey = "Identity:AdminPassword";
    public const string DefaultAdminEmail = "admin@tcg.local";

    public static IHostApplicationBuilder AddIdentityInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddNpgsqlDbContext<IdentityDbContext>(
            ConnectionName,
            configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());

        builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<IdentityDbContext>());
        builder.Services.AddScoped<IUserRepository, UserRepository>();
        builder.Services.AddSingleton<IPasswordHasher>(new Pbkdf2PasswordHasher());

        var key = JwtSettings.SigningKey(builder.Configuration[JwtSettings.SigningKeyConfigKey]);
        builder.Services.AddSingleton<ITokenIssuer>(new JwtTokenIssuer(key));

        return builder;
    }

    /// <summary>
    /// Só em Development: aplica as migrations e cria o admin se ainda não existe. A senha vem de
    /// Identity:AdminPassword (parâmetro secreto gerado pelo AppHost; aparece no dashboard do Aspire). Sem ela, não cria.
    /// </summary>
    public static async Task PrepareIdentityDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<IdentityDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        var configuration = provider.GetRequiredService<IConfiguration>();
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Identity.Infrastructure");
        var email = configuration[AdminEmailConfigKey] ?? DefaultAdminEmail;
        var password = configuration[AdminPasswordConfigKey];
        if (string.IsNullOrWhiteSpace(password))
        {
            LogAdminSkipped(logger, AdminPasswordConfigKey);
            return;
        }

        var users = provider.GetRequiredService<IUserRepository>();
        if (!User.TryNormalizeEmail(email, out var normalized))
        {
            return;
        }

        if (await users.FindByEmailAsync(normalized, cancellationToken) is not null)
        {
            LogAdminExists(logger, normalized, AdminPasswordConfigKey);
            return;
        }

        var hasher = provider.GetRequiredService<IPasswordHasher>();
        var clock = provider.GetService<TimeProvider>() ?? TimeProvider.System;
        var admin = User.Register(normalized, "Administrador", hasher.Hash(password), UserRole.Admin, clock.GetUtcNow());
        users.Add(admin.Value);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            LogAdminCreated(logger, normalized);
        }
        catch (DuplicateKeyException)
        {
            // Outra instância criou o admin ao mesmo tempo: o resultado é o mesmo.
            LogAdminExists(logger, normalized, AdminPasswordConfigKey);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{ConfigKey} não configurado; o admin de desenvolvimento não foi criado.")]
    private static partial void LogAdminSkipped(ILogger logger, string configKey);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Admin de desenvolvimento {Email} já existe; o seed não muda a senha (se {ConfigKey} mudou, a senha antiga continua valendo).")]
    private static partial void LogAdminExists(ILogger logger, string email, string configKey);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin de desenvolvimento criado: {Email}.")]
    private static partial void LogAdminCreated(ILogger logger, string email);
}
