using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using FluentValidation;
using Identity.Application.Abstractions;
using Identity.Domain.Users;

namespace Identity.Application.UseCases.Users;

public sealed record UserResponse(Guid Id, string Email, string Name, string Role, DateTimeOffset RegisteredAt)
{
    public static UserResponse From(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new(user.Id.Value, user.Email, user.Name, UserRoles.ToClaim(user.Role), user.RegisteredAt);
    }
}

public static class UserRoles
{
    /// <summary>Papéis que a própria pessoa escolhe no cadastro. Admin só pelo seed.</summary>
    public static readonly IReadOnlyDictionary<string, UserRole> SelfService =
        new Dictionary<string, UserRole>(StringComparer.OrdinalIgnoreCase)
        {
            ["customer"] = UserRole.Customer,
            ["seller"] = UserRole.Seller,
        };

    public static string ToClaim(UserRole role) => role switch
    {
        UserRole.Customer => "customer",
        UserRole.Seller => "seller",
        UserRole.Admin => "admin",
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };
}

// ---------------------------------------------------------------- Cadastro

public sealed record RegisterUserCommand(string? Email, string? Name, string? Password, string? Role) : ICommand<Guid>;

public sealed class RegisterUserValidator : AbstractValidator<RegisterUserCommand>
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    public RegisterUserValidator()
    {
        RuleFor(c => c.Email).NotEmpty().WithMessage("Informe o e-mail.");
        RuleFor(c => c.Name).NotEmpty().WithMessage("Informe o nome.");
        RuleFor(c => c.Password)
            .NotEmpty().WithMessage("Informe a senha.")
            .MinimumLength(MinPasswordLength).WithMessage($"A senha precisa de pelo menos {MinPasswordLength} caracteres.")
            .MaximumLength(MaxPasswordLength).WithMessage($"A senha aceita no máximo {MaxPasswordLength} caracteres.")
            .Must(p => p is not null && p.Any(char.IsLetter) && p.Any(char.IsDigit))
            .WithMessage("A senha precisa ter letras e números.");
        RuleFor(c => c.Role)
            .Must(r => r is null || UserRoles.SelfService.ContainsKey(r))
            .WithMessage("Papel inválido. Use customer ou seller.");
    }
}

/// <summary>Cria a conta. Sem papel informado, a pessoa é cliente.</summary>
public sealed class RegisterUserHandler(
    IUserRepository users,
    IPasswordHasher hasher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RegisterUserCommand, Guid>
{
    public async Task<Result<Guid>> Handle(RegisterUserCommand command, CancellationToken cancellationToken)
    {
        var role = UserRole.Customer;
        if (command.Role is not null && !UserRoles.SelfService.TryGetValue(command.Role, out role))
        {
            return UserErrors.InvalidRole;
        }

        if (!User.TryNormalizeEmail(command.Email, out var email))
        {
            return UserErrors.InvalidEmail;
        }

        if (await users.FindByEmailAsync(email, cancellationToken) is not null)
        {
            return UserErrors.EmailAlreadyRegistered;
        }

        var registered = User.Register(email, command.Name, hasher.Hash(command.Password ?? string.Empty), role, clock.GetUtcNow());
        if (registered.IsFailure)
        {
            return registered.Error;
        }

        users.Add(registered.Value);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            return UserErrors.EmailAlreadyRegistered;
        }

        return registered.Value.Id.Value;
    }
}

// ---------------------------------------------------------------- Login

public sealed record LoginCommand(string? Email, string? Password) : ICommand<LoginResponse>;

public sealed record LoginResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt, UserResponse User);

/// <summary>
/// Confere e-mail e senha e emite o token. A resposta de erro é a mesma para e-mail inexistente e senha errada, e o
/// hash é conferido mesmo sem usuário, para o tempo de resposta não revelar quem tem conta.
/// </summary>
public sealed class LoginHandler(
    IUserRepository users,
    IPasswordHasher hasher,
    ITokenIssuer tokens,
    TimeProvider clock) : ICommandHandler<LoginCommand, LoginResponse>
{
    public async Task<Result<LoginResponse>> Handle(LoginCommand command, CancellationToken cancellationToken)
    {
        var password = command.Password ?? string.Empty;
        var user = User.TryNormalizeEmail(command.Email, out var email)
            ? await users.FindByEmailAsync(email, cancellationToken)
            : null;

        var valid = hasher.Verify(password, user?.PasswordHash);
        if (user is null || !valid || password.Length == 0)
        {
            return UserErrors.InvalidCredentials;
        }

        var token = tokens.Issue(user, clock.GetUtcNow());
        return new LoginResponse(token.Token, "Bearer", token.ExpiresAt, UserResponse.From(user));
    }
}

// ---------------------------------------------------------------- Quem sou eu

public sealed record GetUserQuery(Guid Id) : IQuery<UserResponse>;

public sealed class GetUserHandler(IUserRepository users) : IQueryHandler<GetUserQuery, UserResponse>
{
    public async Task<Result<UserResponse>> Handle(GetUserQuery query, CancellationToken cancellationToken)
    {
        var user = await users.FindAsync(new UserId(query.Id), cancellationToken);
        return user is null ? UserErrors.NotFound : UserResponse.From(user);
    }
}
