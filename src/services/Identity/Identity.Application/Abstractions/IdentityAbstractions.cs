using Identity.Domain.Users;

namespace Identity.Application.Abstractions;

public interface IUserRepository
{
    Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    Task<User?> FindAsync(UserId id, CancellationToken cancellationToken);

    void Add(User user);
}

/// <summary>Hash de senha com sal e custo alto (PBKDF2 na infraestrutura).</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    /// <summary>
    /// Confere em tempo constante. Hash nulo (usuário inexistente) faz o mesmo trabalho e devolve falso, para o tempo
    /// de resposta não revelar quem tem conta. Hash de formato desconhecido = falso.
    /// </summary>
    bool Verify(string password, string? hash);
}

public sealed record AccessToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Emite o JWT com id, e-mail, nome e papel do usuário.</summary>
public interface ITokenIssuer
{
    AccessToken Issue(User user, DateTimeOffset now);
}
