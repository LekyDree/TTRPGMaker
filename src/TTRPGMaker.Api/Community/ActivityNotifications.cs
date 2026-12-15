using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>
/// Notifies people about likes, downloads, comments and replies, following
/// each recipient's <see cref="NotificationFrequency"/>. Called after the
/// action has been saved; it uses its own DbContext and never throws, so a
/// notification problem can't undo or fail the action.
/// </summary>
public class ActivityNotifier
{
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _clock;
    private readonly ILogger<ActivityNotifier> _logger;

    public ActivityNotifier(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ActivityNotifier> logger)
    {
        _scopes = scopes;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>
    /// A like, download or top-level comment (PostingLiked, PostingDownloaded,
    /// PostingCommented) on a posting: tells its publisher, and accepted
    /// collaborators who turned collaboration notifications on.
    /// </summary>
    public Task PostingActivity(NotificationType type, Guid postingId, Guid actorId, Guid? replyId = null) =>
        Run(async db =>
        {
            var recipients = await db.Users
                .Where(u => db.Postings.Any(p => p.Id == postingId && p.PublisherId == u.Id)
                    || (u.CollaborationNotifications && db.PostingCollaborators.Any(c =>
                        c.PostingId == postingId && c.UserId == u.Id && c.Status == CollaboratorStatus.Accepted)))
                .Select(u => new { u.Id, u.PostNotifications })
                .ToListAsync();

            foreach (var recipient in recipients)
            {
                await Notify(db, type, recipient.Id, recipient.PostNotifications, postingId, null, actorId, replyId);
            }
        });

    /// <summary>A like of, or direct reply to, a comment (CommentLiked, CommentReplied): tells its author.</summary>
    public Task CommentActivity(NotificationType type, Guid commentId, Guid actorId, Guid? replyId = null) =>
        Run(async db =>
        {
            var target = await db.Comments
                .Where(c => c.Id == commentId && c.AuthorId != null && c.DeletedAt == null)
                .Select(c => new { c.PostingId, AuthorId = c.AuthorId!.Value, c.Author!.CommentNotifications })
                .FirstOrDefaultAsync();
            if (target is not null)
            {
                await Notify(db, type, target.AuthorId, target.CommentNotifications, target.PostingId, commentId, actorId, replyId);
            }
        });

    private async Task Run(Func<TTRPGMakerDbContext, Task> work)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            await work(scope.ServiceProvider.GetRequiredService<TTRPGMakerDbContext>());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't send an activity notification.");
        }
    }

    private async Task Notify(
        TTRPGMakerDbContext db, NotificationType type, Guid recipientId, NotificationFrequency frequency,
        Guid postingId, Guid? commentId, Guid actorId, Guid? replyId)
    {
        if (recipientId == actorId || frequency == NotificationFrequency.Never)
        {
            return;
        }

        var now = _clock.GetUtcNow();

        if (type == NotificationType.CommentReplied)
        {
            // Often: every reply at once. Sometimes: the first few replies at once, then the timer.
            var immediate = frequency == NotificationFrequency.Often
                || await db.Comments.CountAsync(c => c.ParentId == commentId && (c.AuthorId == null || c.AuthorId != recipientId))
                    <= NotificationTimers.ImmediateReplies;
            if (immediate)
            {
                db.Notifications.Add(NotificationTimers.Single(type, recipientId, postingId, commentId, actorId, replyId, now));
                await db.SaveChangesAsync();
                return;
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var subjectId = commentId ?? postingId;
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO ""NotificationTimers"" (""UserId"", ""Type"", ""PostingId"", ""CommentId"", ""SubjectId"", ""WindowEndsAt"", ""PendingActorIds"")
            VALUES ({recipientId}, {type.ToString()}, {postingId}, {commentId}, {subjectId}, {DateTimeOffset.UnixEpoch}, {Array.Empty<Guid>()})
            ON CONFLICT (""UserId"", ""Type"", ""SubjectId"") DO NOTHING");

        var timer = (await db.NotificationTimers
            .FromSqlInterpolated($@"SELECT * FROM ""NotificationTimers""
                WHERE ""UserId"" = {recipientId} AND ""Type"" = {type.ToString()} AND ""SubjectId"" = {subjectId} FOR UPDATE")
            .ToListAsync()).Single();

        var window = NotificationTimers.Window(frequency);
        await NotificationTimers.SendDueSummary(db, timer, now, window);

        if (timer.WindowEndsAt <= now)
        {
            // Quiet: notify at once and start the timer.
            db.Notifications.Add(NotificationTimers.Single(type, recipientId, postingId, commentId, actorId, replyId, now));
            timer.WindowEndsAt = now + window;
        }
        else if (!timer.PendingActorIds.Contains(actorId))
        {
            timer.PendingActorIds = timer.PendingActorIds.Append(actorId).ToList();
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}

/// <summary>The timer rules shared by <see cref="ActivityNotifier"/> and the summary sweep.</summary>
public static class NotificationTimers
{
    /// <summary>Replies to a comment notified at once (on Sometimes) before its timer starts.</summary>
    public const int ImmediateReplies = 5;

    public static TimeSpan Window(NotificationFrequency frequency) =>
        frequency == NotificationFrequency.Often ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7);

    public static Notification Single(
        NotificationType type, Guid userId, Guid postingId, Guid? commentId, Guid actorId, Guid? replyId, DateTimeOffset now) => new()
    {
        UserId = userId,
        Type = type,
        PostingId = postingId,
        CommentId = commentId,
        ReplyId = replyId,
        ActorId = actorId,
        Count = 1,
        CreatedAt = now,
    };

    /// <summary>
    /// If the timer's window is over and people are pending, adds the summary
    /// (dated when the window ended) and starts the next window from there.
    /// The caller saves.
    /// </summary>
    public static async Task SendDueSummary(TTRPGMakerDbContext db, NotificationTimer timer, DateTimeOffset now, TimeSpan window)
    {
        if (timer.WindowEndsAt > now || timer.PendingActorIds.Count == 0)
        {
            return;
        }

        var pending = timer.PendingActorIds;
        var existing = await db.Users.Where(u => pending.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        Guid? latest = pending.LastOrDefault(existing.Contains) is var id && id != Guid.Empty ? id : null;

        db.Notifications.Add(new Notification
        {
            UserId = timer.UserId,
            Type = timer.Type,
            PostingId = timer.PostingId,
            CommentId = timer.CommentId,
            ActorId = latest,
            Count = pending.Count,
            CreatedAt = timer.WindowEndsAt,
        });
        timer.PendingActorIds = new List<Guid>();
        timer.WindowEndsAt += window;
    }

    /// <summary>
    /// Sends every summary that's due (just this user's, if given) and clears
    /// timers that ran out with nothing pending. Timers for people who turned
    /// the notifications off are dropped.
    /// </summary>
    public static async Task FlushDue(TTRPGMakerDbContext db, DateTimeOffset now, Guid? userId = null)
    {
        while (true)
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            // Two versions rather than "{userId} IS NULL": Postgres can't type an untyped null parameter there.
            var query = userId is { } only
                ? db.NotificationTimers.FromSqlInterpolated($@"SELECT * FROM ""NotificationTimers""
                    WHERE ""WindowEndsAt"" <= {now} AND ""UserId"" = {only}
                    ORDER BY ""WindowEndsAt"" LIMIT 100 FOR UPDATE SKIP LOCKED")
                : db.NotificationTimers.FromSqlInterpolated($@"SELECT * FROM ""NotificationTimers""
                    WHERE ""WindowEndsAt"" <= {now}
                    ORDER BY ""WindowEndsAt"" LIMIT 100 FOR UPDATE SKIP LOCKED");
            var due = await query.ToListAsync();
            if (due.Count == 0)
            {
                return;
            }

            var userIds = due.Select(t => t.UserId).Distinct().ToList();
            var users = await db.Users.Where(u => userIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => new { u.PostNotifications, u.CommentNotifications, u.CollaborationNotifications });
            var postingIds = due.Select(t => t.PostingId).Distinct().ToList();
            var publishers = await db.Postings.Where(p => postingIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.PublisherId);

            foreach (var timer in due)
            {
                var settings = users[timer.UserId];
                var isComment = timer.CommentId is not null;
                var frequency = isComment ? settings.CommentNotifications : settings.PostNotifications;
                var stillWanted = isComment
                    || (publishers.TryGetValue(timer.PostingId, out var publisher) && publisher == timer.UserId)
                    || settings.CollaborationNotifications;

                if (timer.PendingActorIds.Count == 0 || frequency == NotificationFrequency.Never || !stillWanted)
                {
                    db.NotificationTimers.Remove(timer);
                    continue;
                }

                await SendDueSummary(db, timer, now, Window(frequency));
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
    }
}

/// <summary>Sends due notification summaries about once a minute.</summary>
public class NotificationSweeper : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _clock;
    private readonly ILogger<NotificationSweeper> _logger;

    public NotificationSweeper(IServiceScopeFactory scopes, TimeProvider clock, ILogger<NotificationSweeper> logger)
    {
        _scopes = scopes;
        _clock = clock;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await NotificationTimers.FlushDue(scope.ServiceProvider.GetRequiredService<TTRPGMakerDbContext>(), _clock.GetUtcNow());
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Couldn't send notification summaries.");
            }
        }
    }
}
