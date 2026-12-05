using System.Globalization;
using System.Security.Cryptography;
using Identity.Application.Abstractions;

namespace Identity.Infrastructure.Security;

/// <summary>
/// PBKDF2-HMAC-SHA256 da própria BCL, sem pacote: sal aleatório de 16 bytes, chave de 32 bytes e 600.000 iterações
/// (recomendação da OWASP). Formato guardado: "pbkdf2-sha256$iterações$sal$hash" (Base64), para poder subir o custo
/// depois sem invalidar as senhas antigas.
/// </summary>
public sealed class Pbkdf2PasswordHasher(int iterations = Pbkdf2PasswordHasher.DefaultIterations) : IPasswordHasher
{
    public const int DefaultIterations = 600_000;
    public const string Prefix = "pbkdf2-sha256";

    private const int SaltBytes = 16;
    private const int KeyBytes = 32;

    // Sal fixo só para o caminho "usuário inexistente": faz o mesmo trabalho de uma conferência real.
    private static readonly byte[] DummySalt = new byte[SaltBytes];

    public string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
        return string.Join(
            '$',
            Prefix,
            iterations.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt),
            Convert.ToBase64String(key));
    }

    public bool Verify(string password, string? hash)
    {
        ArgumentNullException.ThrowIfNull(password);

        if (!TryParse(hash, out var storedIterations, out var salt, out var expected))
        {
            Rfc2898DeriveBytes.Pbkdf2(password, DummySalt, iterations, HashAlgorithmName.SHA256, KeyBytes);
            return false;
        }

        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, storedIterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static bool TryParse(string? hash, out int iterations, out byte[] salt, out byte[] key)
    {
        iterations = 0;
        salt = [];
        key = [];
        var parts = hash?.Split('$');
        if (parts is not { Length: 4 } || parts[0] != Prefix
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out iterations) || iterations <= 0)
        {
            return false;
        }

        try
        {
            salt = Convert.FromBase64String(parts[2]);
            key = Convert.FromBase64String(parts[3]);
            return salt.Length > 0 && key.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
