using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>Reads shared by the community controllers.</summary>
public static class PostingQueries
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>How far back "trending" looks.</summary>
    public static readonly TimeSpan TrendingWindow = TimeSpan.FromDays(7);

    /// <summary>
    /// Postings the user may see: anything published (live or deleted), plus
    /// drafts the user is the publisher or a collaborator of.
    /// </summary>
    public static IQueryable<Posting> Visible(TTRPGMakerDbContext db, Guid? userId) =>
        db.Postings.Where(p => p.Status != PostingStatus.Draft
            || (userId != null && (p.PublisherId == userId || p.Collaborators.Any(c => c.UserId == userId))));

    /// <summary>True if the user is the posting's publisher or one of its collaborators (in any state).</summary>
    public static Task<bool> IsInsider(TTRPGMakerDbContext db, Guid postingId, Guid? userId) =>
        userId is null
            ? Task.FromResult(false)
            : db.Postings.AnyAsync(p => p.Id == postingId
                && (p.PublisherId == userId || p.Collaborators.Any(c => c.UserId == userId)));

    public static IQueryable<PostingVersion> WithPackage(this IQueryable<PostingVersion> versions) =>
        versions.Include(v => v.RequiredPackagePosting);

    public static VersionSummary ToSummary(PostingVersion v)
    {
        var checks = DraftChecksOf(v);
        return new(v.Id, v.VersionNumber, v.Name, v.ReleaseNotes, v.CreatedAt, v.PublishedAt, RequiredPackage(v),
            v.PublishedAt is null ? v.SourceId : null, checks?.FormulaErrors, checks?.ExternalReferences);
    }

    public static VersionResponse ToResponse(PostingVersion v)
    {
        var checks = DraftChecksOf(v);
        return new(v.Id, v.VersionNumber, v.Name, v.ReleaseNotes, v.CreatedAt, v.PublishedAt, RequiredPackage(v),
            v.PublishedAt is null ? v.SourceId : null, checks?.FormulaErrors, checks?.ExternalReferences,
            v.Content is null ? null : JsonDocument.Parse(v.Content).RootElement.Clone());
    }

    /// <summary>The stored check results, for the pending draft only.</summary>
    private static DraftChecks? DraftChecksOf(PostingVersion v) =>
        v.PublishedAt is null ? PostingPublishing.ReadChecks(v.Checks) : null;

    private static RequiredPackageResponse? RequiredPackage(PostingVersion v) =>
        v.RequiredPackagePosting is { } p && v.PackageRequirement is { } requirement
            ? new RequiredPackageResponse(p.Id, p.Name, p.Status, requirement)
            : null;

    /// <summary>The latest published version, or null for a draft.</summary>
    public static Task<PostingVersion?> LatestVersion(TTRPGMakerDbContext db, Guid postingId) =>
        db.PostingVersions.AsNoTracking().WithPackage()
            .Where(v => v.PostingId == postingId && v.PublishedAt != null)
            .OrderByDescending(v => v.VersionNumber)
            .FirstOrDefaultAsync();

    /// <summary>The whole posting as this user sees it, or null if they can't see it.</summary>
    public static async Task<PostingResponse?> Load(TTRPGMakerDbContext db, Guid postingId, Guid? userId)
    {
        var posting = await Visible(db, userId)
            .AsNoTracking()
            .Include(p => p.Publisher)
            .Include(p => p.Tags).ThenInclude(t => t.Tag)
            .Include(p => p.Collaborators).ThenInclude(c => c.User)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == postingId);
        if (posting is null)
        {
            return null;
        }

        var insider = userId is not null
            && (posting.PublisherId == userId || posting.Collaborators.Any(c => c.UserId == userId));

        var latest = await LatestVersion(db, postingId);
        var pending = insider
            ? await db.PostingVersions.AsNoTracking().WithPackage()
                .FirstOrDefaultAsync(v => v.PostingId == postingId && v.PublishedAt == null)
            : null;

        bool? liked = null, downloaded = null;
        if (userId is not null)
        {
            liked = await db.PostingLikes.AnyAsync(l => l.PostingId == postingId && l.UserId == userId);
            downloaded = await db.PostingDownloads.AnyAsync(d => d.PostingId == postingId && d.UserId == userId);
        }

        var collaborators = posting.Collaborators
            .Where(c => insider || c.Status == CollaboratorStatus.Accepted)
            .OrderBy(c => c.InvitedAt).ThenBy(c => c.User.Username, StringComparer.Ordinal)
            .Select(ToResponse)
            .ToList();

        return new PostingResponse(
            posting.Id, posting.Kind, posting.Status, posting.Name, posting.Description,
            posting.Publisher is { } u ? new UserRef(u.Id, u.Username) : null,
            posting.LikeCount, posting.DownloadCount, posting.CommentCount, posting.CommentsEnabled,
            posting.CreatedAt, posting.PublishedAt, posting.LastVersionAt, posting.DeletedAt,
            latest is null ? null : ToSummary(latest),
            pending is null ? null : ToSummary(pending),
            posting.Tags.Select(t => t.Tag.Name).OrderBy(n => n, StringComparer.Ordinal).ToList(),
            collaborators,
            liked, downloaded);
    }

    public static CollaboratorResponse ToResponse(PostingCollaborator c) =>
        new(c.UserId, c.User.Username, c.Status, c.InvitedAt, c.RespondedAt);

    /// <summary>
    /// One page of postings, sorted. A null sort means newest first (by
    /// creation), which is what "my postings" uses; browse defaults to likes.
    /// Trending (likes plus downloads in the last week) has no direction.
    /// </summary>
    public static async Task<PostingPage> Page(
        IQueryable<Posting> query, PostingSort? sort, SortDirection? direction, int page, int pageSize, Guid? userId)
    {
        var total = await query.CountAsync();

        var desc = (direction ?? (sort == PostingSort.Alphabetical ? SortDirection.Asc : SortDirection.Desc)) == SortDirection.Desc;
        var since = DateTimeOffset.UtcNow - TrendingWindow;

        IOrderedQueryable<Posting> ordered = sort switch
        {
            null => query.OrderByDescending(p => p.CreatedAt),
            PostingSort.Likes => desc ? query.OrderByDescending(p => p.LikeCount) : query.OrderBy(p => p.LikeCount),
            PostingSort.Downloads => desc ? query.OrderByDescending(p => p.DownloadCount) : query.OrderBy(p => p.DownloadCount),
            PostingSort.Published => desc ? query.OrderByDescending(p => p.PublishedAt) : query.OrderBy(p => p.PublishedAt),
            PostingSort.Alphabetical => desc ? query.OrderByDescending(p => p.Name) : query.OrderBy(p => p.Name),
            PostingSort.Trending => query.OrderByDescending(p =>
                    p.Likes.Count(l => l.CreatedAt >= since) + p.Downloads.Count(d => d.CreatedAt >= since))
                .ThenByDescending(p => p.LikeCount),
            _ => throw new ArgumentOutOfRangeException(nameof(sort)),
        };

        var rows = await ordered
            .ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new
            {
                p.Id, p.Kind, p.Status, p.Name, p.Description,
                PublisherId = (Guid?)p.Publisher!.Id, PublisherName = p.Publisher!.Username,
                p.LikeCount, p.DownloadCount, p.CommentCount, p.CommentsEnabled, p.CreatedAt, p.PublishedAt, p.LastVersionAt,
                LatestVersion = p.Versions.Where(v => v.PublishedAt != null).Max(v => (int?)v.VersionNumber),
                Tags = p.Tags.Select(t => t.Tag.Name).ToList(),
                Liked = userId != null && p.Likes.Any(l => l.UserId == userId),
            })
            .AsNoTracking()
            .ToListAsync();

        var items = rows.Select(r => new PostingSummary(
            r.Id, r.Kind, r.Status, r.Name, r.Description,
            r.PublisherId is { } pid ? new UserRef(pid, r.PublisherName) : null,
            r.LikeCount, r.DownloadCount, r.CommentCount, r.CommentsEnabled, r.CreatedAt, r.PublishedAt, r.LastVersionAt, r.LatestVersion,
            r.Tags.OrderBy(n => n, StringComparer.Ordinal).ToList(),
            userId is null ? null : r.Liked)).ToList();

        return new PostingPage(items, page, pageSize, total);
    }

    /// <summary>Null if fine, otherwise a message for a 400.</summary>
    public static string? CheckPaging(int page, int pageSize) =>
        page < 1 ? "'page' must be 1 or more."
        : pageSize is < 1 or > MaxPageSize ? $"'pageSize' must be between 1 and {MaxPageSize}."
        : null;
}
