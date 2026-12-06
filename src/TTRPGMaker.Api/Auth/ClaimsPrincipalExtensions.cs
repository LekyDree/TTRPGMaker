using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace TTRPGMaker.Api.Auth;

/// <summary>
/// Pulls the current user's id out of the claims on an authenticated
/// request. The access token JWT carries the user's id in the standard
/// "sub" claim (see TokenService.CreateAccessToken) - this is the one
/// place that knows how to read it back out, so controllers don't each
/// re-implement claim parsing.
/// </summary>
public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// Returns the current user's id, or null if the user isn't
    /// authenticated or the token is somehow missing/malformed the "sub"
    /// claim (shouldn't happen for a token we issued ourselves, but we
    /// don't want to throw on a bad/forged token - the [Authorize]
    /// attribute already keeps unauthenticated requests out; this is a
    /// defensive fallback).
    /// </summary>
    public static Guid? GetUserId(this ClaimsPrincipal principal)
    {
        var sub = principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return Guid.TryParse(sub, out var userId) ? userId : null;
    }

    /// <summary>
    /// Same as <see cref="GetUserId"/>, but throws instead of returning
    /// null. Every controller action that calls this is gated by
    /// [Authorize], so a valid signed JWT is already guaranteed - this
    /// just protects against a malformed/missing "sub" claim (which
    /// shouldn't happen for a token we issued ourselves) silently
    /// producing wrong behavior instead of a clear failure. Prefer this
    /// over GetUserId()!.Value in controllers - same effect, but the
    /// exception message actually explains what went wrong.
    /// </summary>
    public static Guid RequireUserId(this ClaimsPrincipal principal)
    {
        return principal.GetUserId()
            ?? throw new InvalidOperationException("Authenticated request is missing a valid user id claim.");
    }
}
