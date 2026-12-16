using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Auth;

/// <summary>The signed-in user's own account.</summary>
[ApiController]
[Route("api/users/me")]
[Authorize]
public class UsersController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly TimeProvider _clock;

    public UsersController(TTRPGMakerDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>
    /// Changes your username: { "username": "..." }. Same rules as registering
    /// (case-sensitive, unique). Anyone can, at any time, including after an
    /// admin reset it. 409 if it's taken.
    /// </summary>
    [HttpPut("username")]
    public async Task<ActionResult<TTRPGMaker.Api.Community.UserRef>> ChangeUsername(TTRPGMaker.Api.Moderation.ChangeUsernameRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username))
        {
            return BadRequest("Username is required.");
        }

        var error = FieldValidation.CheckText<User>(_db, nameof(Domain.User.Username), request.Username, "Username");
        if (error is not null)
        {
            return BadRequest(error);
        }

        var userId = User.RequireUserId();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return NotFound();
        }

        if (user.Username != request.Username)
        {
            if (await _db.Users.AnyAsync(u => u.Username == request.Username))
            {
                return Conflict("That username is already taken.");
            }

            user.Username = request.Username;
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (ex.IsUniqueViolation())
            {
                return Conflict("That username is already taken.");
            }
        }

        return new TTRPGMaker.Api.Community.UserRef(user.Id, user.Username);
    }

    /// <summary>
    /// Permanently deletes the account and everything it owns: characters,
    /// packages (with their abilities and default characters), library
    /// abilities, refresh tokens, likes, shares, notifications and unpublished
    /// drafts. Groups they own pass to their longest-serving GM (or are
    /// orphaned). Published postings stay up with no publisher, and the account's
    /// credits on them show as a deleted user. Body:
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

        // Their characters go first, then their packages (cascading to the
        // abilities and default characters in them), then library abilities,
        // then the user (cascading the rest). Other people's characters made
        // from their packages or abilities keep their content (SetNull).
        try
        {
            await using var transaction = await _db.Database.BeginTransactionAsync();

            // Groups: each group they own passes to its longest-serving GM, or
            // is orphaned with no GM left; an orphaned group nobody is in any
            // more is deleted once their membership is gone.
            var groupIds = await TTRPGMaker.Api.Groups.GroupAccess.HandOver(_db, userId, _clock.GetUtcNow());

            // Community: their likes of postings and comments go (and stop
            // counting); their drafts and pending versions are thrown away. Their
            // published postings stay (publisher set to null), as do their
            // downloads, credits and comments (shown as "Deleted user").
            await _db.Postings.Where(p => p.Likes.Any(l => l.UserId == userId))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.LikeCount, p => p.LikeCount - 1));
            await _db.PostingLikes.Where(l => l.UserId == userId).ExecuteDeleteAsync();
            await _db.Comments.Where(c => _db.CommentLikes.Any(l => l.CommentId == c.Id && l.UserId == userId))
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.LikeCount, c => c.LikeCount - 1));
            await _db.CommentLikes.Where(l => l.UserId == userId).ExecuteDeleteAsync();
            await _db.Postings.Where(p => p.PublisherId == userId && p.Status == PostingStatus.Draft).ExecuteDeleteAsync();
            await _db.PostingVersions.Where(v => v.Posting.PublisherId == userId && v.PublishedAt == null).ExecuteDeleteAsync();

            // Their packages in groups (and the abilities in them) pass to each
            // group's owner, after the hand-over above, or keep no owner in an
            // orphaned group.
            await _db.Packages.Where(p => p.OwnerId == userId && p.GroupId != null)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.OwnerId,
                    p => _db.Groups.Where(g => g.Id == p.GroupId).Select(g => g.OwnerId).FirstOrDefault()));
            await _db.AbilityDefinitions
                .Where(a => a.OwnerId == userId && _db.Packages.Any(p => p.Id == a.PackageId && p.GroupId != null))
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.OwnerId,
                    a => _db.Packages.Where(p => p.Id == a.PackageId).Select(p => p.OwnerId).FirstOrDefault()));

            await _db.Characters.Where(c => c.OwnerId == userId).ExecuteDeleteAsync();
            await _db.Packages.Where(p => p.OwnerId == userId).ExecuteDeleteAsync();
            await _db.AbilityDefinitions.Where(a => a.OwnerId == userId).ExecuteDeleteAsync();
            await _db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync();
            await TTRPGMaker.Api.Groups.GroupAccess.DeleteAbandoned(_db, groupIds);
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
