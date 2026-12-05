using System.Security.Claims;
using BuildingBlocks.Security;
using Identity.Application.Abstractions;
using Identity.Application.UseCases.Users;
using Identity.Domain.Users;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Identity.Infrastructure.Security;

/// <summary>
/// Emite o JWT assinado com HS256 (ADR 0013). Vale 60 minutos e não tem refresh token: ao vencer, faz login de novo.
/// </summary>
public sealed class JwtTokenIssuer(SymmetricSecurityKey key) : ITokenIssuer
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(60);

    private static readonly JsonWebTokenHandler Handler = new();

    public AccessToken Issue(User user, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(user);

        var expires = now + Lifetime;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = JwtSettings.Issuer,
            Audience = JwtSettings.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim(AppClaims.Subject, user.Id.Value.ToString()),
                new Claim(AppClaims.Email, user.Email),
                new Claim(AppClaims.Name, user.Name),
                new Claim(AppClaims.Role, UserRoles.ToClaim(user.Role)),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            ]),
        };

        return new AccessToken(Handler.CreateToken(descriptor), expires);
    }
}
