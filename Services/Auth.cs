using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using HelpApp.Data;
using Microsoft.IdentityModel.Tokens;

namespace HelpApp.Services;

public class AuthOptions
{
    public const string Issuer = "komek";
    public const string Audience = "komek-app";
    public required byte[] Key { get; init; }
    public SymmetricSecurityKey SigningKey => new(Key);
}

public class AuthService(AppDb db, AuthOptions opt)
{
    public static string HashPassword(string password, byte[] salt) =>
        Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32));

    public static (string salt, string hash) NewHash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        return (Convert.ToBase64String(salt), HashPassword(password, salt));
    }

    public static bool Check(User u, string password)
    {
        byte[] expected = Convert.FromBase64String(u.Hash);
        byte[] actual = Convert.FromBase64String(HashPassword(password, Convert.FromBase64String(u.Salt)));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    /// <summary>Создаёт сессию в БД и подписанный JWT, ссылающийся на неё (claim sid).</summary>
    public async Task<string> IssueAsync(User u, string device)
    {
        var s = new Session
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
            UserId = u.Id,
            Expires = DateTime.UtcNow.AddDays(Rules.SessionDays),
            Device = device.Length > 120 ? device[..120] : device
        };
        db.Sessions.Add(s);
        await db.SaveChangesAsync();

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, u.Id.ToString()),
            new Claim("name", u.Name),
            new Claim("sid", s.Id),
            new Claim("role", u.IsAdmin ? "admin" : "user")
        };

        var token = new JwtSecurityToken(
            AuthOptions.Issuer, AuthOptions.Audience, claims,
            expires: s.Expires,
            signingCredentials: new SigningCredentials(opt.SigningKey, SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static byte[] LoadKey(string? secret, bool production)
    {
        if (!string.IsNullOrWhiteSpace(secret) && secret.Length >= 32)
        {
            return Encoding.UTF8.GetBytes(secret);
        }

        if (production)
        {
            throw new InvalidOperationException("JWT_SECRET не задан или короче 32 символов.");
        }

        Console.WriteLine("ВНИМАНИЕ: JWT_SECRET не задан — сгенерирован временный ключ (сессии сбросятся при перезапуске).");
        return RandomNumberGenerator.GetBytes(48);
    }
}

public static class ClaimsExt
{
    public static int Uid(this ClaimsPrincipal p) => int.Parse(p.FindFirst("sub")!.Value);
    public static string Sid(this ClaimsPrincipal p) => p.FindFirst("sid")?.Value ?? "";
    public static bool IsAdmin(this ClaimsPrincipal p) => p.FindFirst("role")?.Value == "admin";
}
