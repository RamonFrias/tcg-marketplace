using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BuildingBlocks.Security;

/// <summary>Papéis do marketplace (claim "role" do JWT). Admin passa em qualquer exigência de papel.</summary>
public static class AppRoles
{
    public const string Customer = "customer";

    public const string Seller = "seller";

    public const string Admin = "admin";

    public static readonly IReadOnlySet<string> All = new HashSet<string>([Customer, Seller, Admin], StringComparer.Ordinal);
}

/// <summary>Nomes das claims emitidas pelo Identity.</summary>
public static class AppClaims
{
    public const string Subject = JwtRegisteredClaimNames.Sub;

    public const string Email = JwtRegisteredClaimNames.Email;

    public const string Name = JwtRegisteredClaimNames.Name;

    public const string Role = "role";
}

/// <summary>
/// Parâmetros do JWT próprio (ADR 0013): HS256 com uma chave compartilhada entre o Identity, que emite, e a borda de
/// cada serviço, que valida. A chave vem da configuração "Jwt:SigningKey" (parâmetro secreto do AppHost); nunca do
/// repositório.
/// </summary>
public static class JwtSettings
{
    public const string SigningKeyConfigKey = "Jwt:SigningKey";

    public const string Issuer = "tcg-marketplace-identity";

    public const string Audience = "tcg-marketplace";

    /// <summary>HS256 exige chave de pelo menos 256 bits.</summary>
    public const int MinKeyBytes = 32;

    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    public static SymmetricSecurityKey SigningKey(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < MinKeyBytes)
        {
            throw new InvalidOperationException(
                $"Configure {SigningKeyConfigKey} com pelo menos {MinKeyBytes} bytes (o AppHost gera e injeta a chave).");
        }

        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
    }

    public static TokenValidationParameters ValidationParameters(SecurityKey key) => new()
    {
        ValidIssuer = Issuer,
        ValidAudience = Audience,
        IssuerSigningKey = key,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateIssuerSigningKey = true,
        ValidateLifetime = true,
        RequireExpirationTime = true,
        RequireSignedTokens = true,
        ClockSkew = ClockSkew,
        NameClaimType = AppClaims.Name,
        RoleClaimType = AppClaims.Role,
    };
}
