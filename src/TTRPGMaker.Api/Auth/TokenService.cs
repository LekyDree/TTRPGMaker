using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Auth;

/// <summary>
/// Mints access tokens (JWTs) and generates/hashes refresh tokens.
/// Stateless with respect to the database - callers are responsible for
/// persisting/looking up RefreshToken rows; this class only knows how to
/// create token values and validate their cryptographic shape.
/// </summary>
public class TokenService
{
    private readonly string _signingKey;
    private readonly string _issuer;
    private readonly string _audience;

    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromHours(1);
    public static readonly TimeSpan RefreshTokenLifetimeDefault = TimeSpan.FromDays(1);
    public static readonly TimeSpan RefreshTokenLifetimeRemembered = TimeSpan.FromDays(30);

    public TokenService(IConfiguration configuration)
    {
        _signingKey = configuration["Jwt:SigningKey"]
            ?? throw new InvalidOperationException("Jwt:SigningKey is not configured.");
        _issuer = configuration["Jwt:Issuer"]
            ?? throw new InvalidOperationException("Jwt:Issuer is not configured.");
        _audience = configuration["Jwt:Audience"]
            ?? throw new InvalidOperationException("Jwt:Audience is not configured.");
    }

    /// <summary>Creates a signed, short-lived JWT identifying the given user.</summary>
    public (string Token, DateTimeOffset ExpiresAt) CreateAccessToken(User user)
    {
        var expiresAt = DateTimeOffset.UtcNow.Add(AccessTokenLifetime);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim("username", user.Username),
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_signingKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            expires: expiresAt.UtcDateTime,
            signingCredentials: credentials);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }

    /// <summary>
    /// Generates a brand new raw refresh token value (cryptographically
    /// random, URL-safe) and its SHA-256 hash for storage. The raw value
    /// is what goes in the cookie; the hash is what's persisted in the
    /// RefreshToken row, never the raw value itself - same principle as
    /// password hashing, so a database leak doesn't hand out usable
    /// tokens.
    /// </summary>
    public (string RawToken, string Hash) GenerateRefreshToken()
    {
        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');

        return (rawToken, HashToken(rawToken));
    }

    public string HashToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
