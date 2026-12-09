using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Auth;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private const string RefreshCookieName = "refreshToken";

    // bcrypt only uses the first 72 bytes of a password, so anything longer
    // would be silently cut off. We reject it up front rather than let two
    // different long passwords that share a 72-byte prefix both "work".
    private const int MaxPasswordBytes = 72;

    private readonly TTRPGMakerDbContext _db;
    private readonly TokenService _tokens;
    private readonly IWebHostEnvironment _environment;

    public AuthController(TTRPGMakerDbContext db, TokenService tokens, IWebHostEnvironment environment)
    {
        _db = db;
        _tokens = tokens;
        _environment = environment;
    }

    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest("Username, email, and password are all required.");
        }

        if (request.Password.Length < 8)
        {
            return BadRequest("Password must be at least 8 characters.");
        }

        if (Encoding.UTF8.GetByteCount(request.Password) > MaxPasswordBytes)
        {
            return BadRequest($"Password can be at most {MaxPasswordBytes} bytes. That's about {MaxPasswordBytes} characters, fewer if it includes accented or non-Latin characters.");
        }

        // Emails are case-insensitive, so they're stored trimmed and lowercase
        // (usernames are NOT - they stay exactly as typed).
        var email = EmailAddresses.Normalize(request.Email);

        // Fully qualified because inside a controller "User" means the request's ClaimsPrincipal.
        var fieldError = FieldValidation.FirstError(
            FieldValidation.CheckText<TTRPGMaker.Domain.User>(_db, nameof(TTRPGMaker.Domain.User.Username), request.Username, "Username"),
            FieldValidation.CheckText<TTRPGMaker.Domain.User>(_db, nameof(TTRPGMaker.Domain.User.Email), email, "Email"),
            FieldValidation.CheckNoNulls(request.Password, "Password"),
            EmailAddresses.Validate(email));
        if (fieldError is not null)
        {
            return BadRequest(fieldError);
        }

        var usernameTaken = await _db.Users.AnyAsync(u => u.Username == request.Username);
        if (usernameTaken)
        {
            return Conflict("That username is already taken.");
        }

        var emailTaken = await _db.Users.AnyAsync(u => u.Email == email);
        if (emailTaken)
        {
            return Conflict("An account with that email already exists.");
        }

        var user = new User
        {
            Username = request.Username,
            Email = email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
        };

        _db.Users.Add(user);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Someone registered the same username or email between our checks and the insert.
            return Conflict("That username or email is already taken.");
        }

        // Registering logs the user in immediately, same as login - issue
        // both tokens right away rather than making them log in separately.
        return await IssueTokensAsync(user, rememberMe: false);
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Identifier) || string.IsNullOrEmpty(request.Password))
        {
            return BadRequest("Username/email and password are required.");
        }

        var identifierError = FieldValidation.CheckNoNulls(request.Identifier, "Username/email");
        if (identifierError is not null)
        {
            return BadRequest(identifierError);
        }

        // Registration never allows a password this long, so it can't be correct -
        // skip the database and the (deliberately slow) hash check.
        if (Encoding.UTF8.GetByteCount(request.Password) > MaxPasswordBytes)
        {
            return Unauthorized("Invalid username/email or password.");
        }

        // The identifier may be a username (case-sensitive, compared as typed) or
        // an email (case-insensitive, so compared in its stored, lowercase form).
        var emailForm = EmailAddresses.Normalize(request.Identifier);

        var user = await _db.Users.FirstOrDefaultAsync(u =>
            u.Username == request.Identifier || u.Email == emailForm);

        // Deliberately the same error for "no such user" and "wrong
        // password" - revealing which one it was lets an attacker enumerate
        // valid usernames/emails.
        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            return Unauthorized("Invalid username/email or password.");
        }

        return await IssueTokensAsync(user, request.RememberMe);
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponse>> Refresh()
    {
        var rawToken = Request.Cookies[RefreshCookieName];
        if (string.IsNullOrEmpty(rawToken))
        {
            return Unauthorized("No refresh token present.");
        }

        var tokenHash = _tokens.HashToken(rawToken);
        var existing = await _db.RefreshTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash);

        // Covers: token never existed, was already rotated/revoked
        // (possible reuse of a stolen token), or has expired. We don't
        // distinguish between these to the caller - all of them mean
        // "you need to log in again." A production system might want to
        // log "revoked token reused" specifically, since that's a strong
        // signal of token theft, but that's a future improvement.
        if (existing is null || existing.RevokedAt is not null || existing.ExpiresAt < DateTimeOffset.UtcNow)
        {
            Response.Cookies.Delete(RefreshCookieName);
            return Unauthorized("Refresh token is invalid or expired.");
        }

        // Rotate: this token is now spent, regardless of what happens next.
        // This change and the new RefreshToken row added inside
        // IssueTokensAsync below are both tracked by the same DbContext,
        // so the single SaveChangesAsync inside IssueTokensAsync persists
        // both in one round trip - no separate save needed here.
        existing.RevokedAt = DateTimeOffset.UtcNow;

        // Preserve whatever "remember me" duration was originally chosen,
        // by checking which lifetime the existing token's expiry implies,
        // rather than assuming a default - a token issued for 30 days
        // should keep getting refreshed at 30-day increments, not silently
        // downgrade to 1 day.
        var originalLifetime = existing.ExpiresAt - existing.CreatedAt;
        var rememberMe = originalLifetime > TokenService.RefreshTokenLifetimeDefault;

        return await IssueTokensAsync(existing.User, rememberMe);
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        var rawToken = Request.Cookies[RefreshCookieName];
        if (!string.IsNullOrEmpty(rawToken))
        {
            var tokenHash = _tokens.HashToken(rawToken);
            var existing = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash);
            if (existing is not null)
            {
                existing.RevokedAt = DateTimeOffset.UtcNow;
                await _db.SaveChangesAsync();
            }
        }

        Response.Cookies.Delete(RefreshCookieName);
        return NoContent();
    }

    /// <summary>
    /// Creates a new access token + refresh token pair for the given user,
    /// persists the refresh token, and sets it as an httpOnly cookie on
    /// the response. Calls SaveChangesAsync, which also flushes any other
    /// pending changes already tracked on this request's DbContext (e.g.
    /// Refresh() marking the old token as revoked before calling this).
    /// </summary>
    private async Task<ActionResult<AuthResponse>> IssueTokensAsync(User user, bool rememberMe)
    {
        var (accessToken, accessTokenExpiresAt) = _tokens.CreateAccessToken(user);
        var (rawRefreshToken, refreshTokenHash) = _tokens.GenerateRefreshToken();

        var lifetime = rememberMe ? TokenService.RefreshTokenLifetimeRemembered : TokenService.RefreshTokenLifetimeDefault;
        var refreshTokenExpiresAt = DateTimeOffset.UtcNow.Add(lifetime);

        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = refreshTokenHash,
            ExpiresAt = refreshTokenExpiresAt,
        });

        await _db.SaveChangesAsync();

        Response.Cookies.Append(RefreshCookieName, rawRefreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = !_environment.IsDevelopment(),
            SameSite = SameSiteMode.Strict,
            Expires = refreshTokenExpiresAt,
        });

        return new AuthResponse(accessToken, accessTokenExpiresAt, user.Id, user.Username);
    }
}
