using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;

namespace TTRPGMaker.Api.Auth;

/// <summary>The signed-in user's own account.</summary>
[ApiController]
[Route("api/users/me")]
[Authorize]
public class UsersController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;

    public UsersController(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// Permanently deletes the account and everything it owns: characters,
    /// packages (with their abilities and default characters), library
    /// abilities, refresh tokens, likes and shares. Published content survives
    /// as ownerless copies with the posting's publisher set to null. Body:
    /// { "password": "..." }. A wrong or missing password is a 401 / 400.
    /// Access tokens stop working immediately, and the refresh cookie is cleared.
    /// </summary>
    [HttpDelete]
    public async Task<IActionResult> Delete(DeleteAccountRequest request)
    {
        if (string.IsNullOrEmpty(request.Password))
        {
            return BadRequest("Your password is required to delete your account.");
        }

        var userId = User.RequireUserId();
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return NoContent(); // already deleted
        }

        // Registration never allows more than bcrypt's 72 bytes, so a longer one can't match.
        if (System.Text.Encoding.UTF8.GetByteCount(request.Password) > 72
            || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            return Unauthorized("That password is incorrect.");
        }

        // Deleted in an order that respects the Restrict foreign keys: characters
        // (and their ability instances) first, since instances point at the
        // user's ability definitions (SourceId) and characters at packages
        // (PackageId). Then packages, which cascade to their abilities and default
        // characters, then library abilities, then the user (cascading the rest).
        try
        {
            await using var transaction = await _db.Database.BeginTransactionAsync();
            await _db.Characters.Where(c => c.OwnerId == userId).ExecuteDeleteAsync();
            await _db.Packages.Where(p => p.OwnerId == userId).ExecuteDeleteAsync();
            await _db.AbilityDefinitions.Where(a => a.OwnerId == userId).ExecuteDeleteAsync();
            await _db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync();
            await transaction.CommitAsync();
        }
        catch (Npgsql.PostgresException ex) when (ex.IsForeignKeyViolation())
        {
            // Something created mid-request still points at the user's content.
            return Conflict("Your account changed while it was being deleted. Please try again.");
        }

        Response.Cookies.Delete("refreshToken");
        return NoContent();
    }
}
