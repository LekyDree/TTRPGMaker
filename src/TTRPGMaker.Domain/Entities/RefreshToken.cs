namespace TTRPGMaker.Domain;

/// <summary>
/// A long-lived token that lets a client silently obtain a new short-lived
/// access token (JWT) without the user re-entering their password. Used to
/// implement "stay logged in" / "remember me" behavior:
///
/// <list type="bullet">
/// <item>The access token (a JWT, not stored in the database at all) is
/// short-lived (1 hour) and is what's actually sent on API requests.</item>
/// <item>The refresh token is what's persisted here, sent to the browser
/// as an httpOnly cookie (so client-side JS can't read it), and has a
/// longer lifetime: 1 day normally, or 30 days if the user checked
/// "remember me" at login.</item>
/// <item>Every time a refresh token is used to mint a new access token, it
/// is rotated: this row is marked <see cref="RevokedAt"/> and a brand new
/// RefreshToken row (and cookie) is issued. A refresh token can only ever
/// be used once. This means a stolen-and-reused refresh token is
/// detectable (the legitimate user's next refresh attempt will fail
/// because their token was already consumed by the thief), and limits how
/// long a stolen token stays useful.</item>
/// <item>Logging out revokes (deletes, or sets RevokedAt) the current
/// refresh token, so it can no longer be used to mint new access
/// tokens - this is the "real logout" a pure stateless JWT can't give
/// you.</item>
/// </list>
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    /// <summary>
    /// SHA-256 hash of the actual token value sent to the client - we
    /// never store the raw token, same principle as password hashing.
    /// The raw token only ever exists in the httpOnly cookie and in
    /// memory for the instant we look it up.
    /// </summary>
    public required string TokenHash { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Set when this token is consumed by a refresh (rotation) or by explicit logout. A non-null value means this token can no longer be used.</summary>
    public DateTimeOffset? RevokedAt { get; set; }
}
