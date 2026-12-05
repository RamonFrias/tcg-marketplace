using Identity.Domain.Users;

namespace Identity.Tests.Domain;

public class UserTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Register_DadosValidos_NormalizaEmailENome()
    {
        var user = User.Register("  Ana@Exemplo.COM ", " Ana Lima ", "hash", UserRole.Seller, Now).Value;

        Assert.Equal("ana@exemplo.com", user.Email);
        Assert.Equal("Ana Lima", user.Name);
        Assert.Equal(UserRole.Seller, user.Role);
        Assert.Equal(Now, user.RegisteredAt);
        Assert.NotEqual(Guid.Empty, user.Id.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sem-arroba.com")]
    [InlineData("@exemplo.com")]
    [InlineData("ana@exemplo")]
    [InlineData("ana@exemplo.")]
    [InlineData("ana@@exemplo.com")]
    [InlineData("ana lima@exemplo.com")]
    public void Register_EmailInvalido_RetornaErro(string? email)
    {
        Assert.Equal(UserErrors.InvalidEmail, User.Register(email, "Ana", "hash", UserRole.Customer, Now).Error);
    }

    [Fact]
    public void Register_EmailLongoDemais_RetornaErro()
    {
        var email = new string('a', User.MaxEmailLength) + "@x.com";

        Assert.Equal(UserErrors.InvalidEmail, User.Register(email, "Ana", "hash", UserRole.Customer, Now).Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Register_SemNome_RetornaErro(string? name)
    {
        Assert.Equal(UserErrors.NameRequired, User.Register("a@b.com", name, "hash", UserRole.Customer, Now).Error);
    }

    [Fact]
    public void Register_NomeLongoDemais_RetornaErro()
    {
        var name = new string('n', User.MaxNameLength + 1);

        Assert.Equal(UserErrors.NameTooLong, User.Register("a@b.com", name, "hash", UserRole.Customer, Now).Error);
    }

    [Fact]
    public void Register_PapelInvalido_RetornaErro()
    {
        Assert.Equal(UserErrors.InvalidRole, User.Register("a@b.com", "Ana", "hash", (UserRole)99, Now).Error);
    }

    [Fact]
    public void Register_HashVazio_LancaPorqueEBugDeProgramacao()
    {
        Assert.Throws<ArgumentException>(() => User.Register("a@b.com", "Ana", " ", UserRole.Customer, Now));
    }
}
