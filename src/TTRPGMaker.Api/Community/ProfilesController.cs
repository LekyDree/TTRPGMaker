using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>Public profiles (a user's live postings), and your own postings in every state.</summary>
[ApiController]
[Authorize]
public class ProfilesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;

    public ProfilesController(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    /// <summary>A user's public profile, by username (case-sensitive).</summary>
    [HttpGet("api/profiles/{username}")]
    [AllowAnonymous]
    public async Task<ActionResult<ProfileResponse>> Get(string username)
    {
        var profile = await _db.Users
            .Where(u => u.Username == username)
            .Select(u => new ProfileResponse(
                u.Id, u.Username, u.CreatedAt,
                u.Postings.Count(p => p.Status == PostingStatus.Active && p.Kind == PostingKind.Ability),
                u.Postings.Count(p => p.Status == PostingStatus.Active && p.Kind == PostingKind.Package),
                u.Postings.Count(p => p.Status == PostingStatus.Active && p.Kind == PostingKind.Character)))
            .FirstOrDefaultAsync();
        return profile is null ? NotFound() : profile;
    }

    /// <summary>
    /// A user's live postings. Optional ?kind=, plus the same ?sort=, ?direction=,
    /// ?page= and ?pageSize= as browsing (default newest published first).
    /// </summary>
    [HttpGet("api/profiles/{username}/postings")]
    [AllowAnonymous]
    public async Task<ActionResult<PostingPage>> Postings(
        string username,
        [FromQuery] PostingKind? kind = null,
        [FromQuery] PostingSort sort = PostingSort.Published,
        [FromQuery] SortDirection? direction = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PostingQueries.DefaultPageSize)
    {
        var error = PostingQueries.CheckPaging(page, pageSize);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var user = await _db.Users.Where(u => u.Username == username).Select(u => (Guid?)u.Id).FirstOrDefaultAsync();
        if (user is null)
        {
            return NotFound();
        }

        var query = _db.Postings.Where(p => p.PublisherId == user && p.Status == PostingStatus.Active);
        if (kind is not null)
        {
            query = query.Where(p => p.Kind == kind);
        }

        return await PostingQueries.Page(query, sort, direction, page, pageSize, User.GetUserId());
    }

    /// <summary>
    /// Your own postings: drafts, live and deleted. Optional ?kind= and
    /// ?status=, newest first, with ?page= and ?pageSize=.
    /// </summary>
    [HttpGet("api/users/me/postings")]
    public async Task<ActionResult<PostingPage>> Mine(
        [FromQuery] PostingKind? kind = null,
        [FromQuery] PostingStatus? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PostingQueries.DefaultPageSize)
    {
        var error = PostingQueries.CheckPaging(page, pageSize);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var userId = User.RequireUserId();
        var query = _db.Postings.Where(p => p.PublisherId == userId);
        if (kind is not null)
        {
            query = query.Where(p => p.Kind == kind);
        }

        if (status is not null)
        {
            query = query.Where(p => p.Status == status);
        }

        return await PostingQueries.Page(query, null, null, page, pageSize, userId);
    }
}
