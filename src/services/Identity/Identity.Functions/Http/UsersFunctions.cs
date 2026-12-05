using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.Functions.Security;
using FluentValidation;
using Identity.Application.UseCases.Users;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Identity.Functions.Http;

/// <summary>Rotas /api/identity: cadastro, login (emite o JWT) e "quem sou eu".</summary>
public sealed class UsersFunctions(
    ICommandHandler<RegisterUserCommand, Guid> register,
    IValidator<RegisterUserCommand> registerValidator,
    ICommandHandler<LoginCommand, LoginResponse> login,
    IQueryHandler<GetUserQuery, UserResponse> getUser)
{
    [Function("RegisterUser")]
    public async Task<IActionResult> Register(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "identity/users")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (command, invalidBody) = await request.ReadJsonAsync<RegisterUserCommand>(cancellationToken);
        if (invalidBody is not null)
        {
            return invalidBody;
        }

        var validation = await registerValidator.ValidateAsync(command!, cancellationToken);
        if (!validation.IsValid)
        {
            return HttpResults.Validation(validation);
        }

        var result = await register.Handle(command!, cancellationToken);
        return result.IsSuccess
            ? new CreatedResult("/api/identity/me", new { id = result.Value })
            : HttpResults.Problem(result.Error);
    }

    [Function("Login")]
    public async Task<IActionResult> Login(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "identity/tokens")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (command, invalidBody) = await request.ReadJsonAsync<LoginCommand>(cancellationToken);
        if (invalidBody is not null)
        {
            return invalidBody;
        }

        var result = await login.Handle(command!, cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    [Function("GetCurrentUser")]
    public async Task<IActionResult> Me(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "identity/me")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request);
        if (denied is not null)
        {
            return denied;
        }

        var result = await getUser.Handle(new GetUserQuery(user!.Id), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }
}

/// <summary>GET /api/identity/health: inclui o check do banco que a integração do Aspire registra.</summary>
public sealed class HealthFunctions(HealthCheckService health)
{
    [Function("IdentityHealth")]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "identity/health")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var report = await health.CheckHealthAsync(cancellationToken);
        return new ContentResult
        {
            Content = report.Status.ToString(),
            ContentType = "text/plain",
            StatusCode = report.Status == HealthStatus.Healthy
                ? StatusCodes.Status200OK
                : StatusCodes.Status503ServiceUnavailable,
        };
    }
}
