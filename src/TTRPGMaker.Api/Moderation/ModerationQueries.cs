using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Community;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Moderation;

/// <summary>Builds the admin views: reports, timelines, item and user histories.</summary>
public static class ModerationQueries
{
    private static UserRef? Ref(User? user) => user is null ? null : new UserRef(user.Id, user.Username);

    public static IQueryable<Report> WithDetails(this IQueryable<Report> reports) =>
        reports.Include(r => r.Reporter).Include(r => r.ReportedUser).Include(r => r.ResolvedBy).Include(r => r.Posting);

    public static AdminReportResponse ToAdmin(Report r) => new(
        r.Id, Ref(r.Reporter), r.PostingId, r.CommentId, r.Posting.Name, Ref(r.ReportedUser), r.ReportedUsername,
        r.Reason, r.Details, r.CommentBody, r.VersionNumber, r.Status, r.CreatedAt, r.ResolvedAt, Ref(r.ResolvedBy));

    public static AdminAppealResponse ToAdmin(Appeal a) => new(
        a.Id, Ref(a.User), a.PostingId, a.CommentId, a.SuspensionId, a.Text, a.Status, a.CreatedAt, a.DecidedAt,
        Ref(a.DecidedBy), a.DecisionNote);

    public static AppealResponse ToResponse(Appeal a) => new(
        a.Id, a.PostingId, a.CommentId, a.SuspensionId, a.Text, a.Status, a.CreatedAt, a.DecidedAt, a.DecisionNote);

    public static SuspensionResponse ToResponse(Suspension s, DateTimeOffset now, bool appealed)
    {
        var active = s.LiftedAt is null && (s.EndsAt is null || s.EndsAt > now);
        return new(s.Id, s.Kind, s.Reason, s.CreatedAt, s.EndsAt, s.LiftedAt, s.LiftNote, active, active && !appealed);
    }

    private static ModerationEventType EventType(ModerationActionType type) => type switch
    {
        ModerationActionType.RemovePosting or ModerationActionType.RemoveComment => ModerationEventType.Removed,
        ModerationActionType.RestorePosting or ModerationActionType.RestoreComment => ModerationEventType.Restored,
        ModerationActionType.DismissReports => ModerationEventType.ReportsDismissed,
        ModerationActionType.ResetUsername => ModerationEventType.UsernameReset,
        ModerationActionType.Suspend => ModerationEventType.Suspended,
        ModerationActionType.LiftSuspension => ModerationEventType.SuspensionLifted,
        ModerationActionType.ApproveAppeal => ModerationEventType.AppealApproved,
        _ => ModerationEventType.AppealDenied,
    };

    private static ModerationEvent FromAction(ModerationAction a) => new(
        a.CreatedAt, EventType(a.Type), Ref(a.Admin), null, a.Note, a.Details, a.PostingId, a.CommentId, null, a.AppealId, a.SuspensionId);

    private static IEnumerable<ModerationEvent> FromAppeal(Appeal a)
    {
        yield return new(a.CreatedAt, ModerationEventType.AppealFiled, Ref(a.User), null, a.Text, null,
            a.PostingId, a.CommentId, null, a.Id, a.SuspensionId);
        if (a.Status == AppealStatus.Withdrawn && a.DecidedAt is { } at)
        {
            yield return new(at, ModerationEventType.AppealWithdrawn, Ref(a.User), null, null, null,
                a.PostingId, a.CommentId, null, a.Id, a.SuspensionId);
        }
    }

    private static ModerationEvent FromReport(Report r) => new(
        r.CreatedAt, ModerationEventType.Reported, Ref(r.Reporter), r.Reason, r.Details, null, r.PostingId, r.CommentId, r.Id, null, null);

    /// <summary>
    /// The review view of a posting (commentId null) or a comment on it, or
    /// null if there's no such item. A comment that has since been deleted is
    /// still shown from its reports.
    /// </summary>
    public static async Task<ItemModerationResponse?> Item(TTRPGMakerDbContext db, Guid postingId, Guid? commentId, DateTimeOffset now)
    {
        var posting = await db.Postings.AsNoTracking().Include(p => p.Publisher).FirstOrDefaultAsync(p => p.Id == postingId);
        if (posting is null || posting.Status == PostingStatus.Draft)
        {
            return null;
        }

        Comment? comment = null;
        var reports = await db.Reports.AsNoTracking().WithDetails()
            .Where(r => r.PostingId == postingId && r.CommentId == commentId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync();
        UserRef? owner;
        string? body;
        if (commentId is { } cid)
        {
            comment = await db.Comments.AsNoTracking().Include(c => c.Author).FirstOrDefaultAsync(c => c.Id == cid && c.PostingId == postingId);
            if (comment is null && reports.Count == 0)
            {
                return null;
            }

            var lastReport = reports.LastOrDefault();
            owner = Ref(comment?.Author) ?? Ref(lastReport?.ReportedUser);
            body = comment?.Body ?? lastReport?.CommentBody;
        }
        else
        {
            owner = Ref(posting.Publisher);
            body = null;
        }

        var actions = await db.ModerationActions.AsNoTracking().Include(a => a.Admin)
            .Where(a => a.PostingId == postingId && a.CommentId == commentId)
            .OrderBy(a => a.CreatedAt)
            .ToListAsync();
        var appeals = await db.Appeals.AsNoTracking().Include(a => a.User)
            .Where(a => a.PostingId == postingId && a.CommentId == commentId)
            .ToListAsync();

        var timeline = reports.Select(FromReport)
            .Concat(actions.Select(FromAction))
            .Concat(appeals.SelectMany(FromAppeal))
            .OrderBy(e => e.At)
            .ToList();

        var latest = commentId is null
            ? await db.PostingVersions.AsNoTracking().WithPackage()
                .Where(v => v.PostingId == postingId && v.PublishedAt != null)
                .OrderByDescending(v => v.VersionNumber)
                .FirstOrDefaultAsync()
            : null;

        var ownerHistory = owner is null ? null : await User(db, owner.Id, now, postingId, commentId);

        return new ItemModerationResponse(
            posting.Id, commentId, posting.Name, posting.Kind, posting.Status, posting.RemovedAt, posting.RemovalNote,
            latest is null ? null : PostingQueries.ToResponse(latest, Viewer.Admin),
            body, comment is not null, comment?.RemovedAt is not null, comment?.DeletedAt is not null,
            owner, timeline, ownerHistory);
    }

    /// <summary>
    /// A user's standing, or null if there's no such user. Reports are every
    /// report about their postings and comments (leaving out one item's, if
    /// given), newest first; History is every admin action on them and every
    /// suspension appeal, oldest first.
    /// </summary>
    public static async Task<UserModerationResponse?> User(
        TTRPGMakerDbContext db, Guid userId, DateTimeOffset now, Guid? excludePostingId = null, Guid? excludeCommentId = null)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return null;
        }

        var reportsQuery = db.Reports.AsNoTracking().WithDetails().Where(r => r.ReportedUserId == userId);
        if (excludePostingId is { } ep)
        {
            reportsQuery = reportsQuery.Where(r => !(r.PostingId == ep && r.CommentId == excludeCommentId));
        }

        var reports = await reportsQuery.OrderByDescending(r => r.CreatedAt).ToListAsync();

        var suspensions = await db.Suspensions.AsNoTracking().Where(s => s.UserId == userId).OrderByDescending(s => s.CreatedAt).ToListAsync();
        var suspensionAppeals = await db.Appeals.AsNoTracking().Include(a => a.User)
            .Where(a => a.UserId == userId && a.SuspensionId != null)
            .ToListAsync();
        var appealed = suspensionAppeals.Select(a => a.SuspensionId).ToHashSet();
        var suspensionResponses = suspensions.Select(s => ToResponse(s, now, appealed.Contains(s.Id))).ToList();

        var actions = await db.ModerationActions.AsNoTracking().Include(a => a.Admin).Where(a => a.UserId == userId).OrderBy(a => a.CreatedAt).ToListAsync();
        var history = actions.Select(FromAction)
            .Concat(suspensionAppeals.SelectMany(FromAppeal))
            .OrderBy(e => e.At)
            .ToList();

        return new UserModerationResponse(
            new UserRef(user.Id, user.Username), user.IsAdmin,
            suspensionResponses.FirstOrDefault(s => s.IsActive), suspensionResponses,
            reports.Select(ToAdmin).ToList(), history);
    }
}
