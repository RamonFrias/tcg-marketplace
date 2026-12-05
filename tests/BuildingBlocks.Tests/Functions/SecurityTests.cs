using System.Security.Claims;
using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.Functions.Security;
using BuildingBlocks.Security;
using BuildingBlocks.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BuildingBlocks.Tests.Functions;

public class SecurityTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();

    private static HttpRequest Request(params Claim[] claims)
    {
        var context = new DefaultHttpContext();
        if (claims.Length > 0)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "jwt", AppClaims.Name, AppClaims.Role));
        }

        return context.Request;
    }

    private static HttpRequest As(string role) =>
        Request(new Claim(AppClaims.Subject, UserId.ToString()), new Claim(AppClaims.Email, "a@b.com"), new Claim(AppClaims.Role, role));

    private static int? StatusOf(IActionResult? result) => (result as ObjectResult)?.StatusCode;

    [Fact]
    public void Authorize_SemToken_Retorna401()
    {
        var (user, denied) = HttpAuth.Authorize(Request(), AppRoles.Seller);

        Assert.Null(user);
        Assert.Equal(401, StatusOf(denied));
    }

    [Fact]
    public void Authorize_PapelErrado_Retorna403()
    {
        var (_, denied) = HttpAuth.Authorize(As(AppRoles.Customer), AppRoles.Seller);

        Assert.Equal(403, StatusOf(denied));
    }

    [Fact]
    public void Authorize_PapelCerto_DevolveOUsuario()
    {
        var (user, denied) = HttpAuth.Authorize(As(AppRoles.Seller), AppRoles.Seller);

        Assert.Null(denied);
        Assert.Equal((UserId, "a@b.com", AppRoles.Seller), (user!.Id, user.Email, user.Role));
    }

    [Fact]
    public void Authorize_Admin_PassaEmQualquerPapel()
    {
        var (user, denied) = HttpAuth.Authorize(As(AppRoles.Admin), AppRoles.Seller);

        Assert.Null(denied);
        Assert.True(user!.IsAdmin);
        Assert.Equal(new Actor(UserId, IsAdmin: true), user.ToActor());
    }

    [Fact]
    public void Authorize_SemPapelExigido_BastaEstarLogado()
    {
        Assert.Null(HttpAuth.Authorize(As(AppRoles.Customer)).Error);
    }

    [Theory]
    [InlineData("nao-e-guid", AppRoles.Seller)]
    [InlineData(null, AppRoles.Seller)]
    public void CurrentUser_SubjectInvalido_NaoAutentica(string? subject, string role)
    {
        var claims = new List<Claim> { new(AppClaims.Role, role) };
        if (subject is not null)
        {
            claims.Add(new Claim(AppClaims.Subject, subject));
        }

        Assert.Null(CurrentUser.From(Request([.. claims]).HttpContext.User));
    }

    [Fact]
    public void CurrentUser_PapelDesconhecido_NaoAutentica()
    {
        var request = Request(new Claim(AppClaims.Subject, UserId.ToString()), new Claim(AppClaims.Role, "superuser"));

        Assert.Null(CurrentUser.From(request.HttpContext.User));
    }

    [Fact]
    public void Actor_CanManage_DonoAdminESemDono()
    {
        var owner = new Actor(UserId, IsAdmin: false);
        var other = new Actor(Guid.CreateVersion7(), IsAdmin: false);
        var admin = new Actor(Guid.CreateVersion7(), IsAdmin: true);

        Assert.True(owner.CanManage(UserId));
        Assert.False(other.CanManage(UserId));
        Assert.True(admin.CanManage(UserId));
        Assert.False(owner.CanManage(null));
        Assert.False(owner.CanManage(Guid.Empty));
        Assert.True(admin.CanManage(null));
    }

    [Theory]
    [InlineData(ErrorType.Unauthorized, 401)]
    [InlineData(ErrorType.Forbidden, 403)]
    public void Problem_ErrosDeAcesso_ViramOStatusCerto(ErrorType type, int status)
    {
        var result = HttpResults.Problem(new Error("X.Code", "mensagem", type));

        Assert.Equal(status, StatusOf(result));
    }
}
