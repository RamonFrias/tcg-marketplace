using System.Security.Claims;
using BuildingBlocks.Application;
using BuildingBlocks.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BuildingBlocks.Functions.Security;

/// <summary>Usuário autenticado, lido das claims do JWT validado.</summary>
public sealed record CurrentUser(Guid Id, string Email, string Role)
{
    public bool IsAdmin => Role == AppRoles.Admin;

    /// <summary>Quem pede, no formato que os commands do Application conhecem.</summary>
    public Actor ToActor() => new(Id, IsAdmin);

    public static CurrentUser? From(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var subject = principal.FindFirst(AppClaims.Subject)?.Value;
        var role = principal.FindFirst(AppClaims.Role)?.Value;
        return Guid.TryParse(subject, out var id) && role is not null && AppRoles.All.Contains(role)
            ? new CurrentUser(id, principal.FindFirst(AppClaims.Email)?.Value ?? string.Empty, role)
            : null;
    }
}

/// <summary>
/// Valida o "Authorization: Bearer" de toda requisição HTTP e, se o token for válido, preenche HttpContext.User. Não
/// recusa nada sozinho: rota aberta continua aberta; quem exige login chama <see cref="HttpAuth.Authorize"/>.
/// Token inválido ou vencido equivale a não ter token.
/// </summary>
internal sealed class JwtAuthenticationMiddleware(TokenValidationParameters parameters) : IFunctionsWorkerMiddleware
{
    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        var http = context.GetHttpContext();
        if (http is not null)
        {
            await JwtBearerAuthenticator.AuthenticateAsync(http, parameters);
        }

        await next(context);
    }
}

/// <summary>A validação do "Authorization: Bearer" em si, separada do middleware para ter teste unitário.</summary>
public static class JwtBearerAuthenticator
{
    private const string BearerPrefix = "Bearer ";

    private static readonly JsonWebTokenHandler Handler = new() { MapInboundClaims = false };

    /// <summary>Preenche <see cref="HttpContext.User"/> se o token for válido; senão não mexe em nada.</summary>
    public static async Task AuthenticateAsync(HttpContext http, TokenValidationParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(parameters);

        var header = http.Request.Headers.Authorization.ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var result = await Handler.ValidateTokenAsync(header[BearerPrefix.Length..].Trim(), parameters);
        if (result.IsValid)
        {
            http.User = new ClaimsPrincipal(result.ClaimsIdentity);
        }
    }
}

/// <summary>Exigência de login e papel nas rotas: 401 sem token válido, 403 com papel errado. Admin passa sempre.</summary>
public static class HttpAuth
{
    public static (CurrentUser? User, IActionResult? Error) Authorize(HttpRequest request, params string[] roles)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(roles);

        var user = CurrentUser.From(request.HttpContext.User);
        if (user is null)
        {
            return (null, Status(StatusCodes.Status401Unauthorized, "Auth.Unauthenticated", "Faça login e envie o token no header Authorization: Bearer."));
        }

        if (roles.Length > 0 && !user.IsAdmin && !roles.Contains(user.Role, StringComparer.Ordinal))
        {
            return (null, Status(StatusCodes.Status403Forbidden, "Auth.Forbidden", "Seu papel não permite esta operação."));
        }

        return (user, null);
    }

    public static IActionResult Forbidden(string detail) => Status(StatusCodes.Status403Forbidden, "Auth.Forbidden", detail);

    private static ObjectResult Status(int status, string title, string detail) =>
        new(new ProblemDetails { Status = status, Title = title, Detail = detail }) { StatusCode = status };
}

public static class JwtAuthenticationRegistration
{
    /// <summary>Liga a validação do JWT na borda do Function App. A chave vem de Jwt:SigningKey.</summary>
    public static IHostApplicationBuilder AddJwtAuthentication(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var key = JwtSettings.SigningKey(builder.Configuration[JwtSettings.SigningKeyConfigKey]);
        builder.Services.AddSingleton(JwtSettings.ValidationParameters(key));
        if (builder is IFunctionsWorkerApplicationBuilder functions)
        {
            functions.UseMiddleware<JwtAuthenticationMiddleware>();
        }

        return builder;
    }
}
