using System.Security.Claims;
using System.Text;
using BuildingBlocks.Functions.Security;
using BuildingBlocks.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BuildingBlocks.Tests.Functions;

public class JwtBearerAuthenticatorTests
{
    private const string Secret = "chave-de-teste-com-mais-de-32-bytes-para-hs256";

    private static readonly TokenValidationParameters Parameters = JwtSettings.ValidationParameters(JwtSettings.SigningKey(Secret));

    private static readonly Guid UserId = Guid.CreateVersion7();

    private static string Token(
        string secret = Secret,
        DateTime? expires = null,
        string issuer = JwtSettings.Issuer,
        string audience = JwtSettings.Audience)
    {
        var expiresAt = expires ?? DateTime.UtcNow.AddMinutes(10);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = expiresAt.AddMinutes(-20),
            IssuedAt = expiresAt.AddMinutes(-20),
            Expires = expiresAt,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
                SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim(AppClaims.Subject, UserId.ToString()),
                new Claim(AppClaims.Role, AppRoles.Seller),
            ]),
        });
    }

    private static async Task<HttpContext> AuthenticateAsync(string? authorization)
    {
        var context = new DefaultHttpContext();
        if (authorization is not null)
        {
            context.Request.Headers.Authorization = authorization;
        }

        await JwtBearerAuthenticator.AuthenticateAsync(context, Parameters);
        return context;
    }

    [Fact]
    public async Task AuthenticateAsync_TokenValido_PreencheOUsuario()
    {
        var context = await AuthenticateAsync($"Bearer {Token()}");

        var user = CurrentUser.From(context.User);
        Assert.Equal((UserId, AppRoles.Seller), (user!.Id, user.Role));
    }

    [Fact]
    public async Task AuthenticateAsync_PrefixoEmMinusculas_Aceita()
    {
        var context = await AuthenticateAsync($"bearer {Token()}");

        Assert.NotNull(CurrentUser.From(context.User));
    }

    public static TheoryData<string, string?> Invalidos()
    {
        var token = Token();
        var semAssinatura = string.Join('.', token.Split('.')[..2]) + ".";
        var algNone = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"alg":"none","typ":"JWT"}""")).TrimEnd('=').Replace('+', '-').Replace('/', '_')
            + "." + token.Split('.')[1] + ".";
        return new TheoryData<string, string?>
        {
            { "sem header", null },
            { "sem prefixo Bearer", token },
            { "outro esquema", $"Basic {token}" },
            { "vencido", $"Bearer {Token(expires: DateTime.UtcNow.AddMinutes(-5))}" },
            { "chave errada", $"Bearer {Token(secret: "outra-chave-com-mais-de-32-bytes-para-hs256!")}" },
            { "issuer errado", $"Bearer {Token(issuer: "outro")}" },
            { "audience errada", $"Bearer {Token(audience: "outra")}" },
            { "sem assinatura", $"Bearer {semAssinatura}" },
            { "alg none", $"Bearer {algNone}" },
            { "lixo", "Bearer abc.def.ghi" },
        };
    }

    [Theory]
    [MemberData(nameof(Invalidos))]
    public async Task AuthenticateAsync_TokenInvalido_NaoAutentica(string cenario, string? authorization)
    {
        var context = await AuthenticateAsync(authorization);

        Assert.True(context.User.Identity?.IsAuthenticated != true, cenario);
        Assert.Null(CurrentUser.From(context.User));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("curta-demais")]
    public void SigningKey_AusenteOuCurta_Lanca(string? secret)
    {
        Assert.Throws<InvalidOperationException>(() => JwtSettings.SigningKey(secret));
    }
}
