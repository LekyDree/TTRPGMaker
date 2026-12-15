using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Community;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Moderation;

/// <summary>
/// Reporting live postings and comments. One report per user per item, ever:
/// it can be withdrawn while open, but once an admin resolves it that user
/// can't report the item again. You can't report your own things, and a
/// suspended user can't report.
/// </summary>
[ApiController]
[Authorize]
public class ReportsController : ControllerBase
{
    private const int MaxListed = 200;

    private readonly TTRPGMakerDbContext _db;
    private readonly TimeProvider _clock;

    public ReportsController(TTRPGMakerDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>
    /// { "reason": Spam|Harassment|HatefulOrExplicit|StolenContent|Username|Other, "details": "..." }
    /// (details required for Other). 409 NotReportable if the posting isn't
    /// live, 409 AlreadyReported if you've reported it before.
    /// </summary>
    [HttpPost("api/postings/{id:guid}/reports")]
    public async Task<ActionResult<ReportResponse>> ReportPosting(Guid id, CreateReportRequest request)
    {
        var userId = User.RequireUserId();
        var posting = await _db.Postings.AsNoTracking().Include(p => p.Publisher)
            .FirstOrDefaultAsync(p => p.Id == id && p.Status != PostingStatus.Draft);
        if (posting is null)
        {
            return NotFound();
        }

        if (posting.Status != PostingStatus.Active)
        {
            return Conflict(new ConflictResponse("NotReportable", "Only live postings can be reported."));
        }

        if (posting.PublisherId == userId)
        {
            return BadRequest("You can't report your own posting.");
        }

        var version = await _db.PostingVersions
            .Where(v => v.PostingId == id && v.PublishedAt != null)
            .MaxAsync(v => (int?)v.VersionNumber);

        return await Create(userId, request, new Report
        {
            PostingId = id,
            ReportedUserId = posting.PublisherId,
            ReportedUsername = posting.Publisher?.Username,
            VersionNumber = version,
        }, posting.Name);
    }

    /// <summary>Same as reporting a posting. 409 NotReportable for a deleted or removed comment.</summary>
    [HttpPost("api/comments/{id:guid}/reports")]
    public async Task<ActionResult<ReportResponse>> ReportComment(Guid id, CreateReportRequest request)
    {
        var userId = User.RequireUserId();
        var comment = await _db.Comments.AsNoTracking().Include(c => c.Author).Include(c => c.Posting)
            .FirstOrDefaultAsync(c => c.Id == id && c.Posting.Status == PostingStatus.Active && c.Posting.CommentsEnabled);
        if (comment is null)
        {
            return NotFound();
        }

        if (comment.DeletedAt is not null || comment.RemovedAt is not null)
        {
            return Conflict(new ConflictResponse("NotReportable", "That comment was deleted or removed."));
        }

        if (comment.AuthorId == userId)
        {
            return BadRequest("You can't report your own comment.");
        }

        return await Create(userId, request, new Report
        {
            PostingId = comment.PostingId,
            CommentId = id,
            ReportedUserId = comment.AuthorId,
            ReportedUsername = comment.Author?.Username,
            CommentBody = comment.Body,
        }, comment.Posting.Name);
    }

    private async Task<ActionResult<ReportResponse>> Create(Guid userId, CreateReportRequest request, Report report, string postingName)
    {
        var details = string.IsNullOrWhiteSpace(request.Details) ? null : request.Details.Trim();
        if (request.Reason == ReportReason.Other && details is null)
        {
            return BadRequest("Please describe the problem when the reason is Other.");
        }

        var error = FieldValidation.CheckText<Report>(_db, nameof(Report.Details), details, "Details");
        if (error is not null)
        {
            return BadRequest(error);
        }

        var suspended = await Suspensions.Check(_db, userId, _clock);
        if (suspended is not null)
        {
            return suspended;
        }

        var already = await _db.Reports.AnyAsync(r => r.ReporterId == userId && r.PostingId == report.PostingId && r.CommentId == report.CommentId);
        if (already)
        {
            return AlreadyReported();
        }

        report.ReporterId = userId;
        report.Reason = request.Reason;
        report.Details = details;
        report.Status = ReportStatus.Open;
        report.CreatedAt = _clock.GetUtcNow();
        _db.Reports.Add(report);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return AlreadyReported();
        }

        return Created($"/api/reports/{report.Id}", ToResponse(report, postingName));
    }

    private ConflictObjectResult AlreadyReported() =>
        Conflict(new ConflictResponse("AlreadyReported", "You've already reported this."));

    /// <summary>Your reports, newest first (the latest 200).</summary>
    [HttpGet("api/users/me/reports")]
    public async Task<ActionResult<List<ReportResponse>>> Mine()
    {
        var userId = User.RequireUserId();
        var reports = await _db.Reports.AsNoTracking().Include(r => r.Posting)
            .Where(r => r.ReporterId == userId)
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Take(MaxListed)
            .ToListAsync();
        // The reporter never published it, so a removed posting's name is hidden from them too.
        return reports.Select(r => ToResponse(r, PostingQueries.NameFor(r.Posting.Status, r.Posting.PublisherId, r.Posting.Name, userId))).ToList();
    }

    /// <summary>Withdraws your report while it's open (then you could report the item again). 409 ReportResolved once resolved.</summary>
    [HttpDelete("api/reports/{id:guid}")]
    public async Task<IActionResult> Withdraw(Guid id)
    {
        var userId = User.RequireUserId();
        var report = await _db.Reports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.ReporterId == userId);
        if (report is null)
        {
            return NotFound();
        }

        var removed = await _db.Reports.Where(r => r.Id == id && r.Status == ReportStatus.Open).ExecuteDeleteAsync();
        return removed > 0
            ? NoContent()
            : Conflict(new ConflictResponse("ReportResolved", "That report has already been resolved."));
    }

    private static ReportResponse ToResponse(Report r, string? postingName) =>
        new(r.Id, r.PostingId, r.CommentId, postingName, r.Reason, r.Details, r.Status, r.CreatedAt, r.ResolvedAt);
}
