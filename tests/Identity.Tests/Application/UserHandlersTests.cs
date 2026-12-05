using BuildingBlocks.Application;
using Identity.Application.Abstractions;
using Identity.Application.UseCases.Users;
using Identity.Domain.Users;
using NSubstitute;

namespace Identity.Tests.Application;

public class UserHandlersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IPasswordHasher _hasher = Substitute.For<IPasswordHasher>();
    private readonly ITokenIssuer _tokens = Substitute.For<ITokenIssuer>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();

    public UserHandlersTests()
    {
        _clock.GetUtcNow().Returns(Now);
        _hasher.Hash(Arg.Any<string>()).Returns(call => $"hash:{call.Arg<string>()}");
        _hasher.Verify(Arg.Any<string>(), Arg.Any<string?>()).Returns(call => call.ArgAt<string?>(1) == $"hash:{call.ArgAt<string>(0)}");
        _tokens.Issue(Arg.Any<User>(), Now).Returns(new AccessToken("jwt", Now.AddHours(1)));
    }

    private RegisterUserHandler Register() => new(_users, _hasher, _unitOfWork, _clock);

    private LoginHandler Login() => new(_users, _hasher, _tokens, _clock);

    private User Existing(string password = "senha123", UserRole role = UserRole.Customer)
    {
        var user = User.Register("ana@exemplo.com", "Ana", $"hash:{password}", role, Now).Value;
        _users.FindByEmailAsync("ana@exemplo.com", Arg.Any<CancellationToken>()).Returns(user);
        return user;
    }

    [Fact]
    public async Task Register_SemPapel_CriaClienteComSenhaEmHash()
    {
        var result = await Register().Handle(new RegisterUserCommand("Ana@Exemplo.com", "Ana", "senha123", null), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _users.Received(1).Add(Arg.Is<User>(u =>
            u.Id.Value == result.Value && u.Role == UserRole.Customer && u.PasswordHash == "hash:senha123" && u.Email == "ana@exemplo.com"));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Register_Lojista_CriaComPapelLojista()
    {
        await Register().Handle(new RegisterUserCommand("l@x.com", "Loja", "senha123", "SELLER"), CancellationToken.None);

        _users.Received(1).Add(Arg.Is<User>(u => u.Role == UserRole.Seller));
    }

    [Fact]
    public async Task Register_PapelAdmin_RetornaErroSemCriar()
    {
        var result = await Register().Handle(new RegisterUserCommand("a@x.com", "Ana", "senha123", "admin"), CancellationToken.None);

        Assert.Equal(UserErrors.InvalidRole, result.Error);
        _users.DidNotReceive().Add(Arg.Any<User>());
    }

    [Fact]
    public async Task Register_EmailJaCadastrado_RetornaConflito()
    {
        Existing();

        var result = await Register().Handle(new RegisterUserCommand(" ANA@exemplo.com", "Ana", "senha123", null), CancellationToken.None);

        Assert.Equal(UserErrors.EmailAlreadyRegistered, result.Error);
    }

    [Fact]
    public async Task Register_CorridaNoBanco_RetornaConflito()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new DuplicateKeyException("dup", new InvalidOperationException())));

        var result = await Register().Handle(new RegisterUserCommand("b@x.com", "Bia", "senha123", null), CancellationToken.None);

        Assert.Equal(UserErrors.EmailAlreadyRegistered, result.Error);
    }

    [Fact]
    public async Task Register_EmailInvalido_RetornaErro()
    {
        var result = await Register().Handle(new RegisterUserCommand("x", "Ana", "senha123", null), CancellationToken.None);

        Assert.Equal(UserErrors.InvalidEmail, result.Error);
    }

    [Fact]
    public async Task Login_SenhaCerta_EmiteTokenComOUsuario()
    {
        var user = Existing(role: UserRole.Seller);

        var result = await Login().Handle(new LoginCommand(" ANA@exemplo.com ", "senha123"), CancellationToken.None);

        Assert.Equal(("jwt", "Bearer"), (result.Value.AccessToken, result.Value.TokenType));
        Assert.Equal(Now.AddHours(1), result.Value.ExpiresAt);
        Assert.Equal((user.Id.Value, "seller"), (result.Value.User.Id, result.Value.User.Role));
    }

    [Fact]
    public async Task Login_SenhaErrada_RetornaCredenciaisInvalidas()
    {
        Existing();

        var result = await Login().Handle(new LoginCommand("ana@exemplo.com", "outra123"), CancellationToken.None);

        Assert.Equal(UserErrors.InvalidCredentials, result.Error);
        _tokens.DidNotReceive().Issue(Arg.Any<User>(), Arg.Any<DateTimeOffset>());
    }

    [Fact]
    public async Task Login_EmailInexistente_ConfereHashMesmoAssimERetornaOMesmoErro()
    {
        var result = await Login().Handle(new LoginCommand("ninguem@x.com", "senha123"), CancellationToken.None);

        Assert.Equal(UserErrors.InvalidCredentials, result.Error);
        _hasher.Received(1).Verify("senha123", null);
    }

    [Theory]
    [InlineData(null, "senha123")]
    [InlineData("ana@exemplo.com", null)]
    public async Task Login_CamposFaltando_RetornaCredenciaisInvalidas(string? email, string? password)
    {
        Existing();

        var result = await Login().Handle(new LoginCommand(email, password), CancellationToken.None);

        Assert.Equal(UserErrors.InvalidCredentials, result.Error);
    }

    [Fact]
    public async Task GetUser_Existente_RetornaSemOHash()
    {
        var user = Existing();
        _users.FindAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);

        var result = await new GetUserHandler(_users).Handle(new GetUserQuery(user.Id.Value), CancellationToken.None);

        Assert.Equal(("ana@exemplo.com", "customer"), (result.Value.Email, result.Value.Role));
    }

    [Fact]
    public async Task GetUser_Inexistente_RetornaNaoEncontrado()
    {
        var result = await new GetUserHandler(_users).Handle(new GetUserQuery(Guid.NewGuid()), CancellationToken.None);

        Assert.Equal(UserErrors.NotFound, result.Error);
    }

    [Theory]
    [InlineData("curta1", false)]
    [InlineData("somenteletras", false)]
    [InlineData("12345678", false)]
    [InlineData("senha123", true)]
    public void Validator_Senha_ExigeOitoCaracteresComLetrasENumeros(string password, bool valid)
    {
        var result = new RegisterUserValidator().Validate(new RegisterUserCommand("a@b.com", "Ana", password, null));

        Assert.Equal(valid, result.IsValid);
    }

    [Fact]
    public void Validator_PapelDesconhecido_Invalido()
    {
        Assert.False(new RegisterUserValidator().Validate(new RegisterUserCommand("a@b.com", "Ana", "senha123", "admin")).IsValid);
    }
}
