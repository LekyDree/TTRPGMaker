using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>
/// Community postings: drafts, publishing, versions, browsing, listing
/// details, tags, credits and lineage. Reading is open to everyone (signed in or not);
/// changing a posting is for its publisher.
/// </summary>
[ApiController]
[Route("api/postings")]
[Authorize]
public class PostingsController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly TimeProvider _clock;

    public PostingsController(TTRPGMakerDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    // ----- Browse and read -----

    /// <summary>
    /// One tab of the community page: ?kind= is required. Optional ?search=
    /// (name or listing description), ?tags= (repeatable, all must match; ability
    /// postings only have tags), ?sort=Likes|Downloads|Published|Alphabetical|Trending
    /// (default Likes), ?direction=Asc|Desc (default Desc, Asc for Alphabetical;
    /// ignored by Trending), ?page= (from 1) and ?pageSize= (default 20, max 100).
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<PostingPage>> Browse(
        [FromQuery] PostingKind? kind,
        [FromQuery] string? search = null,
        [FromQuery] List<string>? tags = null,
        [FromQuery] PostingSort sort = PostingSort.Likes,
        [FromQuery] SortDirection? direction = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PostingQueries.DefaultPageSize)
    {
        if (kind is null)
        {
            return BadRequest("'kind' is required: Ability, Package or Character.");
        }

        var error = PostingQueries.CheckPaging(page, pageSize) ?? FieldValidation.CheckNoNulls(search, "Search");
        if (error is not null)
        {
            return BadRequest(error);
        }

        var query = _db.Postings.Where(p => p.Kind == kind && p.Status == PostingStatus.Active);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim()}%";
            query = query.Where(p => EF.Functions.ILike(p.Name, pattern) || EF.Functions.ILike(p.Description ?? "", pattern));
        }

        foreach (var tag in (tags ?? new List<string>()).Select(TagNames.Normalize).Where(t => t.Length > 0).Distinct())
        {
            query = query.Where(p => p.Tags.Any(t => t.Tag.Name == tag));
        }

        return await PostingQueries.Page(query, sort, direction, page, pageSize, User.GetUserId());
    }

    /// <summary>A posting. Drafts are visible only to their publisher and collaborators; deleted postings show as tombstones.</summary>
    [HttpGet("{id:guid}")]
    [AllowAnonymous]
    public async Task<ActionResult<PostingResponse>> Get(Guid id)
    {
        var posting = await PostingQueries.Load(_db, id, User.GetUserId());
        return posting is null ? NotFound() : posting;
    }

    /// <summary>Published versions, newest first (plus the pending one, for the publisher and collaborators).</summary>
    [HttpGet("{id:guid}/versions")]
    [AllowAnonymous]
    public async Task<ActionResult<List<VersionSummary>>> Versions(Guid id)
    {
        var userId = User.GetUserId();
        if (!await PostingQueries.Visible(_db, userId).AnyAsync(p => p.Id == id))
        {
            return NotFound();
        }

        var insider = await PostingQueries.IsInsider(_db, id, userId);
        var versions = await _db.PostingVersions.AsNoTracking().WithPackage()
            .Where(v => v.PostingId == id && (insider || v.PublishedAt != null))
            .OrderByDescending(v => v.VersionNumber)
            .ToListAsync();
        return versions.Select(v => PostingQueries.ToSummary(v, new Viewer(userId))).ToList();
    }

    /// <summary>One version with its full snapshot (content is null once the posting is deleted, and on a removed posting except for its publisher).</summary>
    [HttpGet("{id:guid}/versions/{versionNumber:int}")]
    [AllowAnonymous]
    public async Task<ActionResult<VersionResponse>> Version(Guid id, int versionNumber)
    {
        var userId = User.GetUserId();
        var posting = await PostingQueries.Visible(_db, userId).AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        if (posting is null)
        {
            return NotFound();
        }

        var insider = await PostingQueries.IsInsider(_db, id, userId);
        var version = await _db.PostingVersions.AsNoTracking().WithPackage()
            .FirstOrDefaultAsync(v => v.PostingId == id && v.VersionNumber == versionNumber && (insider || v.PublishedAt != null));
        return version is null ? NotFound() : PostingQueries.ToResponse(version, new Viewer(userId));
    }

    /// <summary>
    /// Everyone involved in making this posting: its publisher and collaborators,
    /// then everyone credited on the postings it was built from (all the way up).
    /// Each person is listed once with every role they had. Deleted accounts are
    /// only counted, in deletedUserCount.
    /// </summary>
    [HttpGet("{id:guid}/credits")]
    [AllowAnonymous]
    public async Task<ActionResult<CreditsResponse>> Credits(Guid id)
    {
        if (!await PostingQueries.Visible(_db, User.GetUserId()).AnyAsync(p => p.Id == id))
        {
            return NotFound();
        }

        var credits = await _db.PostingCredits.AsNoTracking().Where(c => c.PostingId == id).ToListAsync();

        var userIds = credits.Select(c => c.CreditedUserId).Distinct().ToList();
        var users = await _db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);

        var viaIds = credits.Select(c => c.ViaPostingId).Distinct().ToList();
        var postings = await _db.Postings.Where(p => viaIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => new { p.Name, p.Status, p.PublisherId });
        var viewerId = User.GetUserId();

        var people = credits
            .Where(c => users.ContainsKey(c.CreditedUserId))
            .GroupBy(c => c.CreditedUserId)
            .Select(g => new
            {
                // This posting's own publisher first, then its collaborators, then everyone upstream.
                Rank = g.Any(c => c.ViaPostingId == id && c.Role == CreditRole.Publisher) ? 0
                    : g.Any(c => c.ViaPostingId == id) ? 1 : 2,
                User = new CreditedUser(g.Key, users[g.Key], g
                    .OrderBy(c => c.ViaPostingId == id ? 0 : 1)
                    .ThenBy(c => c.Role)
                    .Select(c => postings.TryGetValue(c.ViaPostingId, out var p)
                        ? new CreditEntry(c.Role, c.ViaPostingId, PostingQueries.NameFor(p.Status, p.PublisherId, p.Name, viewerId), p.Status)
                        : new CreditEntry(c.Role, c.ViaPostingId, "Deleted posting", PostingStatus.Deleted))
                    .ToList()),
            })
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.User.Username, StringComparer.Ordinal)
            .Select(x => x.User)
            .ToList();

        var deleted = userIds.Count(u => !users.ContainsKey(u));
        return new CreditsResponse(people, deleted);
    }

    /// <summary>The postings this one was built from (parents) and the published postings built from it (children).</summary>
    [HttpGet("{id:guid}/lineage")]
    [AllowAnonymous]
    public async Task<ActionResult<LineageResponse>> Lineage(Guid id)
    {
        if (!await PostingQueries.Visible(_db, User.GetUserId()).AnyAsync(p => p.Id == id))
        {
            return NotFound();
        }

        var parentIds = _db.PostingLineages.Where(l => l.ChildPostingId == id).Select(l => l.ParentPostingId);
        var childIds = _db.PostingLineages.Where(l => l.ParentPostingId == id).Select(l => l.ChildPostingId);

        return new LineageResponse(await Refs(parentIds), await Refs(childIds));
    }

    private async Task<List<PostingRef>> Refs(IQueryable<Guid> ids)
    {
        var rows = await _db.Postings
            .Where(p => ids.Contains(p.Id) && p.Status != PostingStatus.Draft)
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Kind, p.Name, p.Status, PublisherId = (Guid?)p.Publisher!.Id, PublisherName = p.Publisher!.Username })
            .ToListAsync();
        var viewerId = User.GetUserId();
        return rows.Select(r => new PostingRef(r.Id, r.Kind, PostingQueries.NameFor(r.Status, r.PublisherId, r.Name, viewerId), r.Status,
            r.PublisherId is { } pid ? new UserRef(pid, r.PublisherName) : null)).ToList();
    }

    // ----- Drafts and publishing -----

    /// <summary>
    /// Saves a draft posting of one of your abilities, packages or characters
    /// (201, status Draft, version 1 pending). Collaborators are invited at
    /// once and can see the draft. Saving never fails on formulas: the pending
    /// version lists formulaErrors and externalReferences instead.
    /// With ?publish=true it is saved and published in one step, with the same
    /// checks as POST .../publish (400 FormulaErrors, 409 CollaboratorsPending,
    /// 409 ExternalReferences until '?acknowledgeWarnings=true'); if any fails,
    /// nothing is saved. requiredPackage is for characters only.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<PostingResponse>> Create(
        CreatePostingRequest request, [FromQuery] bool publish = false, [FromQuery] bool acknowledgeWarnings = false)
    {
        var userId = User.RequireUserId();
        if (await Moderation.Suspensions.Check(_db, userId, _clock) is { } suspended)
        {
            return suspended;
        }

        var error = FieldValidation.CheckText<Posting>(_db, nameof(Posting.Description), request.Description, "Description")
            ?? FieldValidation.CheckText<PostingVersion>(_db, nameof(PostingVersion.ReleaseNotes), request.ReleaseNotes, "Release notes")
            ?? await PostingPublishing.CheckRequiredPackage(_db, request.Kind, request.RequiredPackage);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var (collaborators, collaboratorError) = await PostingPublishing.FindCollaborators(_db, userId, request.Collaborators, _clock.GetUtcNow());
        if (collaboratorError is not null)
        {
            return BadRequest(collaboratorError);
        }

        var snapshot = await PostingSnapshots.Take(_db, userId, request.Kind, request.SourceId);
        if (snapshot is null)
        {
            return BadRequest($"That {request.Kind.ToString().ToLowerInvariant()} doesn't exist.");
        }

        var posting = new Posting
        {
            Kind = request.Kind,
            PublisherId = userId,
            Status = PostingStatus.Draft,
            Name = snapshot.Name,
            Description = Blank(request.Description),
            Tags = snapshot.TagIds.Select(t => new PostingTag { TagId = t }).ToList(),
        };
        var version = new PostingVersion { Posting = posting, VersionNumber = 1, Name = snapshot.Name };
        ApplySnapshot(version, request.SourceId, snapshot);
        version.ReleaseNotes = Blank(request.ReleaseNotes);
        SetRequiredPackage(version, request.RequiredPackage);

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            _db.Postings.Add(posting);
            _db.PostingVersions.Add(version);
            await _db.SaveChangesAsync();

            await PostingPublishing.Invite(_db, posting.Id, userId, collaborators);
            await _db.SaveChangesAsync();

            if (publish)
            {
                // Checked after saving so the collaborator list is real; returning
                // without committing rolls the whole draft back.
                var problem = await PostingPublishing.CheckUpload(_db, posting.Id, version, acknowledgeWarnings);
                if (problem is not null)
                {
                    return problem;
                }

                await PostingPublishing.Publish(_db, posting, version);
            }

            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            // A tag, collaborator or required package went away mid-request.
            return Conflict(new ConflictResponse("Changed", "Something changed while saving. Please try again."));
        }

        return CreatedAtAction(nameof(Get), new { id = posting.Id }, await PostingQueries.Load(_db, posting.Id, userId));
    }

    /// <summary>
    /// Saves a draft of a new version, snapshotted from an item of the
    /// posting's kind (any of yours, not only the original). Collaborators
    /// listed who haven't accepted yet are invited; accepted ones don't confirm
    /// again. Only one draft at a time (409 PendingVersionExists). With
    /// ?publish=true it's published at once, with the same checks and
    /// all-or-nothing behavior as creating a posting.
    /// </summary>
    [HttpPost("{id:guid}/versions")]
    public async Task<ActionResult<PostingResponse>> CreateVersion(
        Guid id, CreateVersionRequest request, [FromQuery] bool publish = false, [FromQuery] bool acknowledgeWarnings = false)
    {
        var userId = User.RequireUserId();
        var posting = await OwnPosting(id, userId);
        if (posting is null)
        {
            return NotFound();
        }

        if (await CheckWritable(posting, userId) is { } blocked)
        {
            return blocked;
        }

        if (await _db.PostingVersions.AnyAsync(v => v.PostingId == id && v.PublishedAt == null))
        {
            return Conflict(new ConflictResponse("PendingVersionExists",
                "This posting already has a draft. Edit, publish or discard it first."));
        }

        var error = FieldValidation.CheckText<PostingVersion>(_db, nameof(PostingVersion.ReleaseNotes), request.ReleaseNotes, "Release notes")
            ?? await PostingPublishing.CheckRequiredPackage(_db, posting.Kind, request.RequiredPackage);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var (collaborators, collaboratorError) = await PostingPublishing.FindCollaborators(_db, userId, request.Collaborators, _clock.GetUtcNow(), id);
        if (collaboratorError is not null)
        {
            return BadRequest(collaboratorError);
        }

        var snapshot = await PostingSnapshots.Take(_db, userId, posting.Kind, request.SourceId);
        if (snapshot is null)
        {
            return BadRequest($"That {posting.Kind.ToString().ToLowerInvariant()} doesn't exist.");
        }

        var version = new PostingVersion
        {
            Posting = posting,
            VersionNumber = await PostingPublishing.NextVersionNumber(_db, id),
            Name = snapshot.Name,
        };
        ApplySnapshot(version, request.SourceId, snapshot);
        version.ReleaseNotes = Blank(request.ReleaseNotes);
        SetRequiredPackage(version, request.RequiredPackage);

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            _db.PostingVersions.Add(version);
            await _db.SaveChangesAsync();

            await PostingPublishing.Invite(_db, id, userId, collaborators);
            await _db.SaveChangesAsync();

            if (publish)
            {
                var problem = await PostingPublishing.CheckUpload(_db, id, version, acknowledgeWarnings);
                if (problem is not null)
                {
                    return problem;
                }

                await PostingPublishing.Publish(_db, posting, version);
            }

            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(new ConflictResponse("PendingVersionExists", "Another draft was saved at the same time. Please try again."));
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while saving. Please try again."));
        }

        return await PostingQueries.Load(_db, id, userId) is { } response ? response : NotFound();
    }

    /// <summary>The pending draft with its content and check results. For the publisher and collaborators.</summary>
    [HttpGet("{id:guid}/draft")]
    public async Task<ActionResult<VersionResponse>> GetDraft(Guid id)
    {
        var userId = User.RequireUserId();
        if (!await PostingQueries.IsInsider(_db, id, userId))
        {
            return NotFound();
        }

        var draft = await _db.PostingVersions.AsNoTracking().WithPackage()
            .FirstOrDefaultAsync(v => v.PostingId == id && v.PublishedAt == null);
        return draft is null ? NotFound() : PostingQueries.ToResponse(draft, new Viewer(userId));
    }

    /// <summary>
    /// Replaces the draft: a fresh snapshot of sourceId (any of your items of
    /// the posting's kind), its release notes and its required package. The
    /// checks are run again. 409 NothingToPublish if there's no draft.
    /// </summary>
    [HttpPut("{id:guid}/draft")]
    public async Task<ActionResult<PostingResponse>> UpdateDraft(Guid id, UpdateDraftRequest request)
    {
        var userId = User.RequireUserId();
        var posting = await OwnPosting(id, userId);
        if (posting is null)
        {
            return NotFound();
        }

        if (await CheckWritable(posting, userId) is { } blocked)
        {
            return blocked;
        }

        var error = FieldValidation.CheckText<PostingVersion>(_db, nameof(PostingVersion.ReleaseNotes), request.ReleaseNotes, "Release notes")
            ?? await PostingPublishing.CheckRequiredPackage(_db, posting.Kind, request.RequiredPackage);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var snapshot = await PostingSnapshots.Take(_db, userId, posting.Kind, request.SourceId);
        if (snapshot is null)
        {
            return BadRequest($"That {posting.Kind.ToString().ToLowerInvariant()} doesn't exist.");
        }

        return await EditDraft(posting, userId, draft =>
        {
            ApplySnapshot(draft, request.SourceId, snapshot);
            draft.ReleaseNotes = Blank(request.ReleaseNotes);
            SetRequiredPackage(draft, request.RequiredPackage);
        });
    }

    private static readonly string[] DraftPatchableFields = { "sourceId", "releaseNotes", "requiredPackage" };

    /// <summary>
    /// Changes only the fields sent: { "sourceId", "releaseNotes", "requiredPackage" }.
    /// Sending sourceId takes a fresh snapshot (and re-runs the checks);
    /// otherwise the content is left as it was. Null clears releaseNotes or
    /// requiredPackage. 409 NothingToPublish if there's no draft.
    /// </summary>
    [HttpPatch("{id:guid}/draft")]
    public async Task<ActionResult<PostingResponse>> PatchDraft(Guid id, JsonElement body)
    {
        var patch = PatchBody.TryParse(body, DraftPatchableFields, out var parseError);
        if (patch is null)
        {
            return BadRequest(parseError);
        }

        var userId = User.RequireUserId();
        var posting = await OwnPosting(id, userId);
        if (posting is null)
        {
            return NotFound();
        }

        if (await CheckWritable(posting, userId) is { } blocked)
        {
            return blocked;
        }

        string? error;
        TakenSnapshot? snapshot = null;
        var sourceId = Guid.Empty;
        if (patch.Has("sourceId"))
        {
            if (!patch.TryGetGuid("sourceId", out sourceId, out error))
            {
                return BadRequest(error);
            }

            snapshot = await PostingSnapshots.Take(_db, userId, posting.Kind, sourceId);
            if (snapshot is null)
            {
                return BadRequest($"That {posting.Kind.ToString().ToLowerInvariant()} doesn't exist.");
            }
        }

        string? releaseNotes = null;
        if (patch.Has("releaseNotes"))
        {
            if (!patch.TryGetString("releaseNotes", allowNull: true, out releaseNotes, out error))
            {
                return BadRequest(error);
            }

            error = FieldValidation.CheckText<PostingVersion>(_db, nameof(PostingVersion.ReleaseNotes), releaseNotes, "Release notes");
            if (error is not null)
            {
                return BadRequest(error);
            }
        }

        RequiredPackageRequest? required = null;
        if (patch.Has("requiredPackage"))
        {
            if (!patch.TryGetObject("requiredPackage", allowNull: true, PostingSnapshots.Json, out required, out error))
            {
                return BadRequest(error);
            }

            error = await PostingPublishing.CheckRequiredPackage(_db, posting.Kind, required);
            if (error is not null)
            {
                return BadRequest(error);
            }
        }

        return await EditDraft(posting, userId, draft =>
        {
            if (snapshot is not null)
            {
                ApplySnapshot(draft, sourceId, snapshot);
            }

            if (patch.Has("releaseNotes"))
            {
                draft.ReleaseNotes = Blank(releaseNotes);
            }

            if (patch.Has("requiredPackage"))
            {
                SetRequiredPackage(draft, required);
            }
        });
    }

    /// <summary>Locks the draft, applies the change, saves. A never-published posting's name follows its draft.</summary>
    private async Task<ActionResult<PostingResponse>> EditDraft(Posting posting, Guid userId, Action<PostingVersion> change)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var draft = await PostingPublishing.LockDraft(_db, posting.Id);
        if (draft is null)
        {
            return Conflict(new ConflictResponse("NothingToPublish", "This posting has no draft. Save one with POST .../versions."));
        }

        change(draft);
        if (posting.Status == PostingStatus.Draft)
        {
            posting.Name = draft.Name;
        }

        try
        {
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while saving. Please try again."));
        }

        return await PostingQueries.Load(_db, posting.Id, userId) is { } response ? response : NotFound();
    }

    /// <summary>
    /// Publishes the draft exactly as it was saved (a never-published posting
    /// goes live; a version draft becomes the latest version). 400
    /// FormulaErrors if its formulas have errors; 409
    /// RequiredPackageUnavailable if its required package posting was
    /// deleted; 409 CollaboratorsPending (with the collaborators) while anyone
    /// hasn't accepted (remove anyone who declined); 409 ExternalReferences
    /// until '?acknowledgeWarnings=true'; 409 NothingToPublish with no draft.
    /// </summary>
    [HttpPost("{id:guid}/publish")]
    public async Task<ActionResult<PostingResponse>> Publish(Guid id, [FromQuery] bool acknowledgeWarnings = false)
    {
        var userId = User.RequireUserId();
        var posting = await OwnPosting(id, userId);
        if (posting is null)
        {
            return NotFound();
        }

        if (await CheckWritable(posting, userId) is { } blocked)
        {
            return blocked;
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var version = await PostingPublishing.LockDraft(_db, id);
        if (version is null)
        {
            return Conflict(new ConflictResponse("NothingToPublish", "This posting has no draft waiting to be published."));
        }

        var problem = await PostingPublishing.CheckUpload(_db, id, version, acknowledgeWarnings);
        if (problem is not null)
        {
            return problem;
        }

        try
        {
            await PostingPublishing.Publish(_db, posting, version);
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while publishing. Please try again."));
        }

        return await PostingQueries.Load(_db, id, userId) is { } response ? response : NotFound();
    }

    /// <summary>
    /// Throws away the pending draft. A posting that was never published is
    /// deleted outright; otherwise only the pending version goes, along with
    /// collaborators who were invited for it and never credited.
    /// </summary>
    [HttpDelete("{id:guid}/draft")]
    public async Task<IActionResult> DiscardDraft(Guid id)
    {
        var userId = User.RequireUserId();
        var posting = await _db.Postings.FirstOrDefaultAsync(p => p.Id == id && p.PublisherId == userId && p.Status != PostingStatus.Deleted);
        if (posting is null)
        {
            return NotFound();
        }

        if (posting.Status == PostingStatus.Draft)
        {
            await _db.Postings.Where(p => p.Id == id).ExecuteDeleteAsync();
            return NoContent();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var removed = await _db.PostingVersions.Where(v => v.PostingId == id && v.PublishedAt == null).ExecuteDeleteAsync();
        if (removed == 0)
        {
            return Conflict(new ConflictResponse("NothingToPublish", "This posting has no draft to discard."));
        }

        await _db.PostingCollaborators
            .Where(c => c.PostingId == id
                && !_db.PostingCredits.Any(k => k.PostingId == id && k.ViaPostingId == id && k.CreditedUserId == c.UserId))
            .ExecuteDeleteAsync();
        await transaction.CommitAsync();
        return NoContent();
    }

    // ----- Edit and delete -----

    private static readonly string[] PatchableFields = { "description", "commentsEnabled" };

    /// <summary>
    /// Edits the listing: { "description": ... } (null clears it) and
    /// { "commentsEnabled": bool } (off hides every comment and stops new ones;
    /// turning it back on shows them again).
    /// </summary>
    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<PostingResponse>> Patch(Guid id, JsonElement body)
    {
        var patch = PatchBody.TryParse(body, PatchableFields, out var parseError);
        if (patch is null)
        {
            return BadRequest(parseError);
        }

        var userId = User.RequireUserId();
        var posting = await OwnPosting(id, userId);
        if (posting is null)
        {
            return NotFound();
        }

        if (await CheckWritable(posting, userId) is { } blocked)
        {
            return blocked;
        }

        if (patch.Has("description"))
        {
            if (!patch.TryGetString("description", allowNull: true, out var description, out var error))
            {
                return BadRequest(error);
            }

            error = FieldValidation.CheckText<Posting>(_db, nameof(Posting.Description), description, "Description");
            if (error is not null)
            {
                return BadRequest(error);
            }

            posting.Description = Blank(description);
        }

        if (patch.Has("commentsEnabled"))
        {
            if (!patch.TryGetBool("commentsEnabled", out var enabled, out var error))
            {
                return BadRequest(error);
            }

            posting.CommentsEnabled = enabled;
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound();
        }

        return await PostingQueries.Load(_db, id, userId) is { } response ? response : NotFound();
    }

    /// <summary>
    /// Adds one tag to an ability posting (create it first with POST /api/tags).
    /// Works on drafts too. The posting's tags become the ability's tags when
    /// someone downloads it. Adding a tag it already has does nothing.
    /// </summary>
    [HttpPost("{id:guid}/tags/{tagId:guid}")]
    public async Task<IActionResult> AddTag(Guid id, Guid tagId)
    {
        var userId = User.RequireUserId();
        var posting = await OwnPosting(id, userId);
        if (posting is null)
        {
            return NotFound("Posting not found.");
        }

        if (await CheckWritable(posting, userId) is { } blocked)
        {
            return blocked;
        }

        if (posting.Kind != PostingKind.Ability)
        {
            return BadRequest("Only ability postings have tags.");
        }

        if (!await _db.Tags.AnyAsync(t => t.Id == tagId))
        {
            return NotFound("Tag not found.");
        }

        if (!await _db.PostingTags.AnyAsync(t => t.PostingId == id && t.TagId == tagId))
        {
            _db.PostingTags.Add(new PostingTag { PostingId = id, TagId = tagId });
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (ex.IsUniqueViolation())
            {
                // An identical request added it first - the goal is met.
            }
            catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
            {
                return NotFound("The posting or tag no longer exists.");
            }
        }

        return NoContent();
    }

    /// <summary>Removes one tag from an ability posting. Removing a tag it doesn't have does nothing.</summary>
    [HttpDelete("{id:guid}/tags/{tagId:guid}")]
    public async Task<IActionResult> RemoveTag(Guid id, Guid tagId)
    {
        var userId = User.RequireUserId();
        var posting = await OwnPosting(id, userId);
        if (posting is null)
        {
            return NotFound("Posting not found.");
        }

        if (await CheckWritable(posting, userId) is { } blocked)
        {
            return blocked;
        }

        if (posting.Kind != PostingKind.Ability)
        {
            return BadRequest("Only ability postings have tags.");
        }

        await _db.PostingTags.Where(t => t.PostingId == id && t.TagId == tagId).ExecuteDeleteAsync();
        return NoContent();
    }

    /// <summary>
    /// Deletes a posting. A draft is deleted outright. A published posting
    /// becomes a tombstone: it leaves browse and can't be liked or downloaded,
    /// its versions' content and all its comments are removed, but its name,
    /// credits and lineage stay.
    /// Copies people already downloaded are theirs and aren't touched.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = User.RequireUserId();
        var posting = await _db.Postings.FirstOrDefaultAsync(p => p.Id == id && p.PublisherId == userId);
        if (posting is null || posting.Status == PostingStatus.Deleted)
        {
            return posting is null ? NotFound() : NoContent();
        }

        if (posting.Status == PostingStatus.Draft)
        {
            await _db.Postings.Where(p => p.Id == id).ExecuteDeleteAsync();
            return NoContent();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();

        // The status changes first: that locks the posting row, which comment
        // writes also lock, so no comment can slip in after the delete below.
        await _db.Postings.Where(p => p.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.Status, PostingStatus.Deleted)
            .SetProperty(p => p.DeletedAt, DateTimeOffset.UtcNow)
            .SetProperty(p => p.CommentCount, 0));
        await _db.Comments.Where(c => c.PostingId == id).ExecuteDeleteAsync();
        await _db.NotificationTimers.Where(t => t.PostingId == id).ExecuteDeleteAsync();
        await _db.PostingVersions.Where(v => v.PostingId == id && v.PublishedAt == null).ExecuteDeleteAsync();

        // A posting moderators have looked at, or been asked to, keeps its
        // content for them (nobody else sees a deleted posting's content).
        var keepContent = await _db.Reports.AnyAsync(r => r.PostingId == id && r.CommentId == null)
            || await _db.ModerationActions.AnyAsync(a => a.PostingId == id && a.CommentId == null);
        await _db.PostingVersions.Where(v => v.PostingId == id).ExecuteUpdateAsync(s => s
            .SetProperty(v => v.Content, v => keepContent ? v.Content : null)
            .SetProperty(v => v.Checks, (string?)null));

        // Appeals of the posting or its (now deleted) comments are moot.
        var now = _clock.GetUtcNow();
        await _db.Appeals.Where(a => a.PostingId == id && a.Status == AppealStatus.Pending).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.Status, AppealStatus.Withdrawn)
            .SetProperty(a => a.DecidedAt, now));
        await _db.PostingTags.Where(t => t.PostingId == id).ExecuteDeleteAsync();
        await _db.PostingCollaborators
            .Where(c => c.PostingId == id && c.Status != CollaboratorStatus.Accepted)
            .ExecuteDeleteAsync();
        await transaction.CommitAsync();
        return NoContent();
    }

    /// <summary>
    /// Null if the user may change this posting of theirs: 409 PostingRemoved
    /// while moderators have it removed (it can still be deleted, or appealed),
    /// 403 Suspended while the user is suspended.
    /// </summary>
    private async Task<ActionResult?> CheckWritable(Posting posting, Guid userId)
    {
        if (posting.Status == PostingStatus.Removed)
        {
            return Conflict(new ConflictResponse("PostingRemoved",
                "Moderators removed this posting, so it can't be changed. You can appeal or delete it."));
        }

        return await Moderation.Suspensions.Check(_db, userId, _clock);
    }

    /// <summary>A posting of yours that isn't deleted, or null.</summary>
    private Task<Posting?> OwnPosting(Guid id, Guid userId) =>
        _db.Postings.FirstOrDefaultAsync(p => p.Id == id && p.PublisherId == userId && p.Status != PostingStatus.Deleted);

    private static void ApplySnapshot(PostingVersion version, Guid sourceId, TakenSnapshot snapshot)
    {
        version.Name = snapshot.Name;
        version.Content = snapshot.Content;
        version.OriginPostingIds = snapshot.Origins;
        version.SourceId = sourceId;
        version.Checks = PostingSnapshots.Serialize(PostingPublishing.RunChecks(snapshot));
    }

    private static void SetRequiredPackage(PostingVersion version, RequiredPackageRequest? required)
    {
        version.RequiredPackagePostingId = required?.PostingId;
        version.PackageRequirement = required?.Requirement;
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
