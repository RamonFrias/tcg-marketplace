using System.Security.Claims;
using BuildingBlocks.Security;
using Identity.Domain.Users;
using Identity.Infrastructure.Security;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Identity.Tests.Infrastructure;

public class SecurityTests
{
    private const string Key = "chave-de-teste-com-mais-de-32-bytes-0123456789";

    // Poucas iterações só para o teste ser rápido; o custo real fica no padrão.
    private readonly Pbkdf2PasswordHasher _hasher = new(iterations: 1_000);

    [Fact]
    public void Hash_MesmaSenha_GeraHashesDiferentesPorCausaDoSal()
    {
        Assert.NotEqual(_hasher.Hash("senha123"), _hasher.Hash("senha123"));
        Assert.StartsWith("pbkdf2-sha256$1000$", _hasher.Hash("senha123"), StringComparison.Ordinal);
    }

    [Fact]
    public void Verify_SenhaCerta_True_SenhaErrada_False()
    {
        var hash = _hasher.Hash("senha123");

        Assert.True(_hasher.Verify("senha123", hash));
        Assert.False(_hasher.Verify("senha124", hash));
    }

    [Fact]
    public void Verify_HashComOutroCusto_AindaConfere()
    {
        var oldHash = new Pbkdf2PasswordHasher(iterations: 500).Hash("senha123");

        Assert.True(_hasher.Verify("senha123", oldHash));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("md5$abc")]
    [InlineData("pbkdf2-sha256$x$c2Fs$aGFzaA==")]
    [InlineData("pbkdf2-sha256$1000$***$aGFzaA==")]
    public void Verify_HashAusenteOuInvalido_False(string? hash)
    {
        Assert.False(_hasher.Verify("senha123", hash));
    }

    [Fact]
    public void DefaultIterations_SegueAOwasp()
    {
        Assert.Equal(600_000, Pbkdf2PasswordHasher.DefaultIterations);
    }

    [Fact]
    public async Task Issue_TokenValidaComOsParametrosCompartilhados()
    {
        var now = DateTimeOffset.UtcNow;
        var user = User.Register("ana@exemplo.com", "Ana", "hash", UserRole.Seller, now).Value;
        var key = JwtSettings.SigningKey(Key);

        var token = new JwtTokenIssuer(key).Issue(user, now);
        var result = await new JsonWebTokenHandler { MapInboundClaims = false }
            .ValidateTokenAsync(token.Token, JwtSettings.ValidationParameters(key));

        Assert.True(result.IsValid);
        var identity = result.ClaimsIdentity;
        Assert.Equal(user.Id.Value.ToString(), identity.FindFirst(AppClaims.Subject)?.Value);
        Assert.Equal("seller", identity.FindFirst(AppClaims.Role)?.Value);
        Assert.Equal("ana@exemplo.com", identity.FindFirst(AppClaims.Email)?.Value);
        Assert.True(new ClaimsPrincipal(identity).IsInRole(AppRoles.Seller));
        Assert.Equal(now + JwtTokenIssuer.Lifetime, token.ExpiresAt);
    }

    [Fact]
    public async Task Issue_TokenAssinadoComOutraChave_NaoValida()
    {
        var now = DateTimeOffset.UtcNow;
        var user = User.Register("ana@exemplo.com", "Ana", "hash", UserRole.Customer, now).Value;
        var token = new JwtTokenIssuer(JwtSettings.SigningKey(Key)).Issue(user, now);

        var result = await new JsonWebTokenHandler()
            .ValidateTokenAsync(token.Token, JwtSettings.ValidationParameters(JwtSettings.SigningKey(Key + "-outra")));

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Issue_TokenVencido_NaoValida()
    {
        var past = DateTimeOffset.UtcNow.AddHours(-3);
        var user = User.Register("ana@exemplo.com", "Ana", "hash", UserRole.Customer, past).Value;
        var key = JwtSettings.SigningKey(Key);

        var token = new JwtTokenIssuer(key).Issue(user, past);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, JwtSettings.ValidationParameters(key));

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("curta")]
    public void SigningKey_AusenteOuCurta_Lanca(string? secret)
    {
        Assert.Throws<InvalidOperationException>(() => JwtSettings.SigningKey(secret));
    }
}
