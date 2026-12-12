namespace TTRPGMaker.Api.Auth;

public record RegisterRequest(string Username, string Email, string Password);

/// <summary>
/// Identifier can be either a username or an email - the login endpoint
/// checks both columns so users don't have to remember which one they
/// registered with.
/// </summary>
public record LoginRequest(string Identifier, string Password, bool RememberMe);

/// <summary>
/// Returned by register/login/refresh. The access token is a short-lived
/// JWT the client attaches to API requests (Authorization: Bearer ...).
/// The refresh token is NOT included here - it's set as an httpOnly
/// cookie by the server and never exposed to client-side JS.
/// </summary>
public record AuthResponse(string AccessToken, DateTimeOffset AccessTokenExpiresAt, Guid UserId, string Username);

/// <summary>
/// Body of DELETE /api/users/me. The current password is required so a
/// stolen access token alone can't delete the account.
/// </summary>
public record DeleteAccountRequest(string? Password);
