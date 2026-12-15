using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Moderation;

/// <summary>Only admins (User.IsAdmin) get through; anyone else gets 403 NotAdmin.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AdminOnlyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var userId = context.HttpContext.User.GetUserId();
        var db = context.HttpContext.RequestServices.GetRequiredService<TTRPGMakerDbContext>();
        if (userId is null || !await db.Users.AnyAsync(u => u.Id == userId && u.IsAdmin))
        {
            context.Result = new ObjectResult(new ConflictResponse("NotAdmin", "Only admins can do this.")) { StatusCode = StatusCodes.Status403Forbidden };
        }
    }
}

/// <summary>Who is suspended, and the 403 a suspended user gets.</summary>
public static class Suspensions
{
    /// <summary>The user's active suspension (not lifted, and not past its end), or null.</summary>
    public static Task<Suspension?> Active(TTRPGMakerDbContext db, Guid userId, DateTimeOffset now) =>
        db.Suspensions.AsNoTracking()
            .Where(s => s.UserId == userId && s.LiftedAt == null && (s.EndsAt == null || s.EndsAt > now))
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync();

    public static ObjectResult Problem(Suspension suspension) =>
        new(new ConflictResponse("Suspended", suspension.EndsAt is { } ends
            ? $"Your account is suspended until {ends:u}, so you can't post, comment or report until then."
            : "Your account is suspended, so you can't post, comment or report."))
        { StatusCode = StatusCodes.Status403Forbidden };

    /// <summary>A 403 Suspended if the user is suspended, otherwise null.</summary>
    public static async Task<ObjectResult?> Check(TTRPGMakerDbContext db, Guid userId, TimeProvider clock) =>
        await Active(db, userId, clock.GetUtcNow()) is { } active ? Problem(active) : null;
}

/// <summary>
/// The moderation steps: removing and restoring postings and comments,
/// suspending and lifting, resetting usernames, resolving reports. Each logs
/// a <see cref="ModerationAction"/> and sends the moderation notifications
/// (which are always sent, with no actor, so admins stay anonymous). Callers
/// run these inside a transaction and lock the posting row first (the same
/// order as comment writes); each method saves.
/// </summary>
public class ModerationService
{
    private readonly TTRPGMakerDbContext _db;
    private readonly TimeProvider _clock;

    public ModerationService(TTRPGMakerDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public DateTimeOffset Now => _clock.GetUtcNow();

    /// <summary>The posting, locked FOR UPDATE and tracked.</summary>
    public async Task<Posting?> LockPosting(Guid id) =>
        (await _db.Postings.FromSqlInterpolated($"SELECT * FROM \"Postings\" WHERE \"Id\" = {id} FOR UPDATE").ToListAsync()).FirstOrDefault();

    /// <summary>The comment, locked FOR UPDATE and tracked. Lock its posting first.</summary>
    public async Task<Comment?> LockComment(Guid id) =>
        (await _db.Comments.FromSqlInterpolated($"SELECT * FROM \"Comments\" WHERE \"Id\" = {id} FOR UPDATE").ToListAsync()).FirstOrDefault();

    // ----- Postings -----

    /// <summary>
    /// Removes a live posting (hidden, content kept). A posting already removed
    /// by a suspension becomes an individual removal, so lifting the suspension
    /// won't bring it back.
    /// </summary>
    public async Task RemovePosting(Posting posting, Guid adminId, string? note)
    {
        if (posting.Status == PostingStatus.Active)
        {
            posting.Status = PostingStatus.Removed;
            posting.RemovedAt = Now;
            Notify(NotificationType.PostingRemoved, posting.PublisherId, posting.Id, note: note);
        }

        posting.RemovalNote = note ?? posting.RemovalNote;
        posting.RemovedBySuspensionId = null;
        Log(ModerationActionType.RemovePosting, adminId, posting.PublisherId, posting.Id, note: note);
        await _db.SaveChangesAsync();
    }

    /// <summary>Puts a removed posting back. Pending appeals of it are approved. notify=false when an appeal decision notifies instead.</summary>
    public async Task RestorePosting(Posting posting, Guid adminId, string? note, bool notify = true)
    {
        posting.Status = PostingStatus.Active;
        posting.RemovedBySuspensionId = null;
        if (notify)
        {
            Notify(NotificationType.PostingRestored, posting.PublisherId, posting.Id, note: note);
        }

        Log(ModerationActionType.RestorePosting, adminId, posting.PublisherId, posting.Id, note: note);
        await CloseAppeals(a => a.PostingId == posting.Id && a.CommentId == null, adminId, note);
        await _db.SaveChangesAsync();
    }

    // ----- Comments -----

    /// <summary>Removes a comment ("[removed by moderators]", body kept). Lock its posting first.</summary>
    public async Task RemoveComment(Comment comment, Guid adminId, string? note)
    {
        if (comment.RemovedAt is null && comment.DeletedAt is null)
        {
            comment.RemovedAt = Now;
            await _db.Postings.Where(p => p.Id == comment.PostingId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.CommentCount, p => p.CommentCount - 1));
            Notify(NotificationType.CommentRemoved, comment.AuthorId, comment.PostingId, comment.Id, note);
        }

        comment.RemovalNote = note ?? comment.RemovalNote;
        comment.RemovedBySuspensionId = null;
        Log(ModerationActionType.RemoveComment, adminId, comment.AuthorId, comment.PostingId, comment.Id, note);
        await _db.SaveChangesAsync();
    }

    public async Task RestoreComment(Comment comment, Guid adminId, string? note, bool notify = true)
    {
        comment.RemovedAt = null;
        comment.RemovedBySuspensionId = null;
        await _db.Postings.Where(p => p.Id == comment.PostingId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.CommentCount, p => p.CommentCount + 1));
        if (notify)
        {
            Notify(NotificationType.CommentRestored, comment.AuthorId, comment.PostingId, comment.Id, note);
        }

        Log(ModerationActionType.RestoreComment, adminId, comment.AuthorId, comment.PostingId, comment.Id, note);
        await CloseAppeals(a => a.CommentId == comment.Id, adminId, note);
        await _db.SaveChangesAsync();
    }

    // ----- Users -----

    /// <summary>
    /// Suspends a user. Null and an error message if they can't be: admins
    /// can't be suspended, and a user can't get a second suspension while one
    /// is active, except that a permanent one replaces an active week. A
    /// permanent suspension removes every live posting and comment of theirs.
    /// itemPostingId/itemCommentId tie the log entry to the reported item.
    /// </summary>
    public async Task<(Suspension? Suspension, string? Error)> Suspend(
        Guid userId, SuspensionKind kind, string? note, Guid adminId, Guid? itemPostingId = null, Guid? itemCommentId = null)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return (null, "That user's account has been deleted.");
        }

        if (user.IsAdmin)
        {
            return (null, "Admins can't be suspended.");
        }

        var now = Now;
        var active = await _db.Suspensions
            .Where(s => s.UserId == userId && s.LiftedAt == null && (s.EndsAt == null || s.EndsAt > now))
            .ToListAsync();
        if (active.Any(s => s.Kind == SuspensionKind.Permanent) || (kind == SuspensionKind.Week && active.Count > 0))
        {
            return (null, "That user is already suspended.");
        }

        foreach (var week in active)
        {
            week.LiftedAt = now;
            week.LiftedById = adminId;
            week.LiftNote = "Replaced by a permanent suspension.";
        }

        var suspension = new Suspension
        {
            UserId = userId,
            Kind = kind,
            Reason = note,
            CreatedAt = now,
            EndsAt = kind == SuspensionKind.Week ? now + TimeSpan.FromDays(7) : null,
            CreatedById = adminId,
        };
        _db.Suspensions.Add(suspension);
        await _db.SaveChangesAsync();

        if (kind == SuspensionKind.Permanent)
        {
            await _db.Postings
                .Where(p => p.PublisherId == userId && p.Status == PostingStatus.Active)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.Status, PostingStatus.Removed)
                    .SetProperty(p => p.RemovedAt, now)
                    .SetProperty(p => p.RemovalNote, note)
                    .SetProperty(p => p.RemovedBySuspensionId, suspension.Id));

            var live = _db.Comments.Where(c => c.AuthorId == userId && c.DeletedAt == null && c.RemovedAt == null);
            await ChangeCommentCounts(live, -1, comments => comments.ExecuteUpdateAsync(s => s
                .SetProperty(c => c.RemovedAt, now)
                .SetProperty(c => c.RemovalNote, note)
                .SetProperty(c => c.RemovedBySuspensionId, suspension.Id)));
        }

        Notify(NotificationType.AccountSuspended, userId, note: note, suspensionId: suspension.Id);
        Log(ModerationActionType.Suspend, adminId, userId, itemPostingId, itemCommentId, note, suspensionId: suspension.Id,
            details: kind.ToString());
        await _db.SaveChangesAsync();
        return (suspension, null);
    }

    /// <summary>
    /// Lifts a suspension and brings back what it removed (items removed
    /// individually stay removed). notify=false when an appeal decision notifies instead.
    /// </summary>
    public async Task Lift(Suspension suspension, Guid adminId, string? note, bool notify = true)
    {
        var now = Now;
        suspension.LiftedAt = now;
        suspension.LiftedById = adminId;
        suspension.LiftNote = note;

        await _db.Postings
            .Where(p => p.RemovedBySuspensionId == suspension.Id && p.Status == PostingStatus.Removed)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, PostingStatus.Active)
                .SetProperty(p => p.RemovedBySuspensionId, (Guid?)null));

        var removed = _db.Comments.Where(c => c.RemovedBySuspensionId == suspension.Id && c.DeletedAt == null && c.RemovedAt != null);
        await ChangeCommentCounts(removed, +1, comments => comments.ExecuteUpdateAsync(s => s
            .SetProperty(c => c.RemovedAt, (DateTimeOffset?)null)
            .SetProperty(c => c.RemovedBySuspensionId, (Guid?)null)));

        if (notify)
        {
            Notify(NotificationType.SuspensionLifted, suspension.UserId, note: note, suspensionId: suspension.Id);
        }

        Log(ModerationActionType.LiftSuspension, adminId, suspension.UserId, note: note, suspensionId: suspension.Id);
        await CloseAppeals(a => a.SuspensionId == suspension.Id, adminId, note);
        await _db.SaveChangesAsync();
    }

    /// <summary>
    /// Runs a bulk change on some comments, adjusting each posting's
    /// CommentCount by delta per comment. Postings are locked in id order.
    /// </summary>
    private async Task ChangeCommentCounts(IQueryable<Comment> comments, int delta, Func<IQueryable<Comment>, Task> change)
    {
        var counts = await comments.GroupBy(c => c.PostingId).Select(g => new { PostingId = g.Key, Count = g.Count() })
            .OrderBy(x => x.PostingId).ToListAsync();
        foreach (var row in counts)
        {
            await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Postings\" WHERE \"Id\" = {row.PostingId} FOR UPDATE");
            await change(comments.Where(c => c.PostingId == row.PostingId));
            await _db.Postings.Where(p => p.Id == row.PostingId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.CommentCount, p => p.CommentCount + delta * row.Count));
        }
    }

    /// <summary>Gives the user a random unused username ("user-" and 8 hex digits). Null if the account is gone.</summary>
    public async Task<string?> ResetUsername(Guid userId, Guid adminId, string? note, Guid? itemPostingId = null, Guid? itemCommentId = null)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return null;
        }

        string name;
        do
        {
            name = "user-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        }
        while (await _db.Users.AnyAsync(u => u.Username == name));

        var old = user.Username;
        user.Username = name;
        Notify(NotificationType.UsernameReset, userId, note: note);
        Log(ModerationActionType.ResetUsername, adminId, userId, itemPostingId, itemCommentId, note, details: $"{old} -> {name}");
        await _db.SaveChangesAsync();
        return name;
    }

    // ----- Reports and appeals -----

    /// <summary>
    /// Resolves every open report of the item (ActionTaken or Dismissed) and
    /// tells the reporters. A dismissal is logged; actions log themselves.
    /// Returns how many reports were resolved.
    /// </summary>
    public async Task<int> ResolveReports(Guid postingId, Guid? commentId, Guid adminId, bool actionTaken, Guid? ownerId, string? note)
    {
        var reports = await _db.Reports
            .Where(r => r.PostingId == postingId && r.CommentId == commentId && r.Status == ReportStatus.Open)
            .ToListAsync();
        var commentExists = commentId is { } c && await _db.Comments.AnyAsync(x => x.Id == c);

        foreach (var report in reports)
        {
            report.Status = actionTaken ? ReportStatus.ActionTaken : ReportStatus.Dismissed;
            report.ResolvedAt = Now;
            report.ResolvedById = adminId;
            Notify(actionTaken ? NotificationType.ReportActionTaken : NotificationType.ReportDismissed,
                report.ReporterId, postingId, commentExists ? commentId : null);
        }

        if (!actionTaken)
        {
            Log(ModerationActionType.DismissReports, adminId, ownerId, postingId, commentId, note);
        }

        await _db.SaveChangesAsync();
        return reports.Count;
    }

    /// <summary>Marks pending appeals matching the filter Approved (the thing was restored some other way).</summary>
    private async Task CloseAppeals(System.Linq.Expressions.Expression<Func<Appeal, bool>> which, Guid adminId, string? note)
    {
        var pending = await _db.Appeals.Where(which).Where(a => a.Status == AppealStatus.Pending).ToListAsync();
        foreach (var appeal in pending)
        {
            appeal.Status = AppealStatus.Approved;
            appeal.DecidedAt = Now;
            appeal.DecidedById = adminId;
            appeal.DecisionNote = note;
        }
    }

    // ----- Helpers -----

    public void Notify(NotificationType type, Guid? userId, Guid? postingId = null, Guid? commentId = null, string? note = null,
        Guid? suspensionId = null, Guid? appealId = null)
    {
        if (userId is null)
        {
            return;
        }

        _db.Notifications.Add(new Notification
        {
            UserId = userId.Value,
            Type = type,
            PostingId = postingId,
            CommentId = commentId,
            Note = note,
            SuspensionId = suspensionId,
            AppealId = appealId,
            CreatedAt = Now,
        });
    }

    public void Log(ModerationActionType type, Guid adminId, Guid? userId, Guid? postingId = null, Guid? commentId = null,
        string? note = null, Guid? suspensionId = null, Guid? appealId = null, string? details = null) =>
        _db.ModerationActions.Add(new ModerationAction
        {
            Type = type,
            AdminId = adminId,
            UserId = userId,
            PostingId = postingId,
            CommentId = commentId,
            SuspensionId = suspensionId,
            AppealId = appealId,
            Note = note,
            Details = details,
            CreatedAt = Now,
        });
}
