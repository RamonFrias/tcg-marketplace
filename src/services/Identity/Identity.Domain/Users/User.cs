using BuildingBlocks.SharedKernel;

namespace Identity.Domain.Users;

public readonly record struct UserId(Guid Value)
{
    public static UserId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}

/// <summary>Papel do usuário no marketplace. Admin não se cadastra pela API: nasce do seed.</summary>
public enum UserRole
{
    Customer = 1,
    Seller = 2,
    Admin = 3,
}

/// <summary>
/// Conta de acesso ao marketplace. Guarda só o hash da senha; quem gera e confere o hash é a infraestrutura.
/// </summary>
public sealed class User : AggregateRoot<UserId>
{
    public const int MaxEmailLength = 254;
    public const int MaxNameLength = 120;
    public const int MaxPasswordHashLength = 200;

    private User(UserId id, string email, string name, string passwordHash, UserRole role, DateTimeOffset registeredAt)
        : base(id)
    {
        Email = email;
        Name = name;
        PasswordHash = passwordHash;
        Role = role;
        RegisteredAt = registeredAt;
    }

    /// <summary>E-mail em minúsculas e sem espaços: é o login e é único.</summary>
    public string Email { get; private set; }

    public string Name { get; private set; }

    public string PasswordHash { get; private set; }

    public UserRole Role { get; private set; }

    public DateTimeOffset RegisteredAt { get; private set; }

    public static Result<User> Register(string? email, string? name, string passwordHash, UserRole role, DateTimeOffset now)
    {
        if (!TryNormalizeEmail(email, out var normalizedEmail))
        {
            return UserErrors.InvalidEmail;
        }

        var normalizedName = name?.Trim() ?? string.Empty;
        if (normalizedName.Length == 0)
        {
            return UserErrors.NameRequired;
        }

        if (normalizedName.Length > MaxNameLength)
        {
            return UserErrors.NameTooLong;
        }

        if (!Enum.IsDefined(role))
        {
            return UserErrors.InvalidRole;
        }

        if (string.IsNullOrWhiteSpace(passwordHash) || passwordHash.Length > MaxPasswordHashLength)
        {
            throw new ArgumentException("O hash da senha é gerado pela infraestrutura e não pode ser vazio.", nameof(passwordHash));
        }

        return new User(UserId.New(), normalizedEmail, normalizedName, passwordHash, role, now);
    }

    /// <summary>Formato básico (algo@dominio.tld), sem espaços, até 254 caracteres. Confirmação por e-mail fica para depois.</summary>
    public static bool TryNormalizeEmail(string? email, out string normalized)
    {
        normalized = email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalized.Length is 0 or > MaxEmailLength || normalized.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var at = normalized.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at != normalized.LastIndexOf('@'))
        {
            return false;
        }

        var domain = normalized[(at + 1)..];
        var dot = domain.LastIndexOf('.');
        return dot > 0 && dot < domain.Length - 1;
    }
}

public static class UserErrors
{
    public static readonly Error InvalidEmail = Error.Validation("User.InvalidEmail", "Informe um e-mail válido.");

    public static readonly Error NameRequired = Error.Validation("User.NameRequired", "Informe o nome.");

    public static readonly Error NameTooLong =
        Error.Validation("User.NameTooLong", $"O nome aceita no máximo {User.MaxNameLength} caracteres.");

    public static readonly Error InvalidRole =
        Error.Validation("User.InvalidRole", "Papel inválido. No cadastro, use customer ou seller.");

    public static readonly Error EmailAlreadyRegistered =
        Error.Conflict("User.EmailAlreadyRegistered", "Já existe uma conta com este e-mail.");

    public static readonly Error InvalidCredentials =
        Error.Unauthorized("User.InvalidCredentials", "E-mail ou senha incorretos.");

    public static readonly Error NotFound = Error.NotFound("User.NotFound", "Usuário não encontrado.");
}
