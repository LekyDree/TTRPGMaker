using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>
/// Liking a live posting (your own included). PUT and DELETE are idempotent;
/// the like row and the cached LikeCount change in one statement each, so
/// double clicks can't skew the count.
/// </summary>
[ApiController]
[Route("api/postings/{id:guid}/like")]
[Authorize]
public class PostingLikesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly ActivityNotifier _notifier;

    public PostingLikesController(TTRPGMakerDbContext db, ActivityNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    [HttpPut]
    public async Task<ActionResult<LikeResponse>> Like(Guid id)
    {
        var userId = User.RequireUserId();
        if (!await _db.Postings.AnyAsync(p => p.Id == id && p.Status == PostingStatus.Active))
        {
            return NotFound();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var added = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"PostingLikes\" (\"UserId\", \"PostingId\") VALUES ({userId}, {id}) ON CONFLICT (\"UserId\", \"PostingId\") DO NOTHING");
        if (added > 0)
        {
            await _db.Postings.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.LikeCount, p => p.LikeCount + 1));
        }

        await transaction.CommitAsync();
        if (added > 0)
        {
            await _notifier.PostingActivity(NotificationType.PostingLiked, id, userId);
        }

        return await Result(id, true);
    }

    [HttpDelete]
    public async Task<ActionResult<LikeResponse>> Unlike(Guid id)
    {
        var userId = User.RequireUserId();
        if (!await _db.Postings.AnyAsync(p => p.Id == id && p.Status == PostingStatus.Active))
        {
            return NotFound();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var removed = await _db.PostingLikes.Where(l => l.PostingId == id && l.UserId == userId).ExecuteDeleteAsync();
        if (removed > 0)
        {
            await _db.Postings.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.LikeCount, p => p.LikeCount - 1));
        }

        await transaction.CommitAsync();
        return await Result(id, false);
    }

    private async Task<LikeResponse> Result(Guid id, bool liked) =>
        new(liked, await _db.Postings.Where(p => p.Id == id).Select(p => p.LikeCount).FirstAsync());
}
