using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>The formula checks stored on a version when its snapshot is taken.</summary>
public record DraftChecks(List<FormulaProblem> FormulaErrors, List<ExternalReference> ExternalReferences);

/// <summary>The publishing steps shared by saving drafts, editing them and publishing them.</summary>
public static class PostingPublishing
{
    public const int MaxCollaborators = 50;

    /// <summary>The users named as collaborators (unique, existing, not the publisher), or an error message.</summary>
    public static async Task<(List<User> Users, string? Error)> FindCollaborators(
        TTRPGMakerDbContext db, Guid publisherId, List<string>? usernames, DateTimeOffset now, Guid? postingId = null)
    {
        if (usernames is null || usernames.Count == 0)
        {
            return (new List<User>(), null);
        }

        if (usernames.Any(string.IsNullOrWhiteSpace))
        {
            return (new List<User>(), "Collaborator usernames can't be blank.");
        }

        var names = usernames.Distinct(StringComparer.Ordinal).ToList();
        if (names.Count > MaxCollaborators)
        {
            return (new List<User>(), $"A posting can have at most {MaxCollaborators} collaborators.");
        }

        var users = await db.Users.Where(u => names.Contains(u.Username)).ToListAsync();
        var missing = names.FirstOrDefault(n => users.All(u => u.Username != n));
        if (missing is not null)
        {
            return (new List<User>(), $"There's no user named '{missing}'.");
        }

        if (users.Any(u => u.Id == publisherId))
        {
            return (new List<User>(), "You can't add yourself as a collaborator.");
        }

        // Suspended users can't be added as new collaborators (ones already on the posting stay).
        var ids = users.Select(u => u.Id).ToList();
        var suspended = await db.Suspensions
            .Where(s => ids.Contains(s.UserId) && s.LiftedAt == null && (s.EndsAt == null || s.EndsAt > now)
                && !(postingId != null && db.PostingCollaborators.Any(c => c.PostingId == postingId && c.UserId == s.UserId)))
            .Select(s => s.User.Username)
            .FirstOrDefaultAsync();
        if (suspended is not null)
        {
            return (new List<User>(), $"'{suspended}' is suspended and can't be added as a collaborator.");
        }

        return (users, null);
    }

    /// <summary>Null if the required package is fine for this kind of posting, otherwise a message for a 400.</summary>
    public static async Task<string?> CheckRequiredPackage(TTRPGMakerDbContext db, PostingKind kind, RequiredPackageRequest? required)
    {
        if (required is null)
        {
            return null;
        }

        if (kind != PostingKind.Character)
        {
            return "Only character postings can point at a required package.";
        }

        var exists = await db.Postings.AnyAsync(p =>
            p.Id == required.PostingId && p.Kind == PostingKind.Package && p.Status == PostingStatus.Active);
        return exists ? null : "That package posting doesn't exist.";
    }

    /// <summary>Runs the formula checks on a fresh snapshot. Stored on the version as <see cref="PostingVersion.Checks"/>.</summary>
    public static DraftChecks RunChecks(TakenSnapshot snapshot)
    {
        if (snapshot.Definitions is not null)
        {
            var (errors, external) = PublishChecks.CheckDefinitions(snapshot.Definitions);
            return new DraftChecks(errors, external);
        }

        return new DraftChecks(snapshot.CharacterErrors ?? new List<FormulaProblem>(), new List<ExternalReference>());
    }

    public static DraftChecks ReadChecks(string? json) =>
        json is null ? new DraftChecks(new List<FormulaProblem>(), new List<ExternalReference>())
            : PostingSnapshots.Deserialize<DraftChecks>(json);

    /// <summary>
    /// Everything that must hold before a draft goes live, in this order:
    /// 400 FormulaErrors if any formula has an error; 409
    /// RequiredPackageUnavailable if its required package posting was deleted;
    /// 409 CollaboratorsPending while any collaborator hasn't accepted; 409
    /// ExternalReferences if formulas reference abilities that aren't included
    /// (until ?acknowledgeWarnings=true). Null when it can be published.
    /// </summary>
    public static async Task<ObjectResult?> CheckUpload(
        TTRPGMakerDbContext db, Guid postingId, PostingVersion version, bool acknowledgeWarnings)
    {
        var checks = ReadChecks(version.Checks);

        if (checks.FormulaErrors.Count > 0)
        {
            return new BadRequestObjectResult(new PublishProblemResponse("FormulaErrors",
                "Some formulas have errors. Fix them and update the draft before publishing.", FormulaErrors: checks.FormulaErrors));
        }

        if (version.PackageRequirement is not null)
        {
            var available = version.RequiredPackagePostingId is { } packageId
                && await db.Postings.AnyAsync(p => p.Id == packageId && p.Status == PostingStatus.Active);
            if (!available)
            {
                return new ConflictObjectResult(new ConflictResponse("RequiredPackageUnavailable",
                    "The package posting this character points at has been deleted. Change or remove it on the draft."));
            }
        }

        var waiting = await db.PostingCollaborators
            .Include(c => c.User)
            .Where(c => c.PostingId == postingId && c.Status != CollaboratorStatus.Accepted)
            .OrderBy(c => c.InvitedAt)
            .ToListAsync();
        if (waiting.Count > 0)
        {
            return new ConflictObjectResult(new PublishProblemResponse("CollaboratorsPending",
                "Every collaborator has to accept before this can be published. Remove anyone who declined.",
                Collaborators: waiting.Select(PostingQueries.ToResponse).ToList()));
        }

        if (checks.ExternalReferences.Count > 0 && !acknowledgeWarnings)
        {
            return new ConflictObjectResult(new PublishProblemResponse("ExternalReferences",
                "Some formulas reference abilities that aren't included, so they won't work unless the downloader has them. " +
                "Resend with '?acknowledgeWarnings=true' to publish anyway.", ExternalReferences: checks.ExternalReferences));
        }

        return null;
    }

    /// <summary>The posting's pending version, locked (FOR UPDATE) for the current transaction so edits and publishing don't interleave.</summary>
    public static async Task<PostingVersion?> LockDraft(TTRPGMakerDbContext db, Guid postingId)
    {
        // ToList rather than FirstOrDefault, so EF runs the SQL as written instead of wrapping it.
        var rows = await db.PostingVersions
            .FromSqlInterpolated($"SELECT * FROM \"PostingVersions\" WHERE \"PostingId\" = {postingId} AND \"PublishedAt\" IS NULL FOR UPDATE")
            .ToListAsync();
        return rows.FirstOrDefault();
    }

    /// <summary>Invites users (again, if they declined) and notifies them. Accepted collaborators are left alone.</summary>
    public static async Task Invite(TTRPGMakerDbContext db, Guid postingId, Guid publisherId, IEnumerable<User> users)
    {
        var ids = users.Select(u => u.Id).ToList();
        var existing = await db.PostingCollaborators
            .Where(c => c.PostingId == postingId && ids.Contains(c.UserId))
            .ToDictionaryAsync(c => c.UserId);
        var now = DateTimeOffset.UtcNow;

        foreach (var id in ids)
        {
            if (existing.TryGetValue(id, out var row))
            {
                if (row.Status == CollaboratorStatus.Accepted)
                {
                    continue;
                }

                row.Status = CollaboratorStatus.Pending;
                row.InvitedAt = now;
                row.RespondedAt = null;
            }
            else
            {
                db.PostingCollaborators.Add(new PostingCollaborator
                {
                    PostingId = postingId, UserId = id, Status = CollaboratorStatus.Pending, InvitedAt = now,
                });
            }

            db.Notifications.Add(new Notification
            {
                UserId = id, Type = NotificationType.CollaborationInvite, PostingId = postingId, ActorId = publisherId,
            });
        }
    }

    /// <summary>
    /// Publishes a pending version: it becomes the latest, the posting goes
    /// live if it was a draft, and the version's origins become lineage edges
    /// and credits (the posting's own publisher and accepted collaborators,
    /// plus every credit of every parent posting). Saves.
    /// </summary>
    public static async Task Publish(TTRPGMakerDbContext db, Posting posting, PostingVersion version)
    {
        var now = DateTimeOffset.UtcNow;
        version.PublishedAt = now;
        posting.Name = version.Name;
        posting.LastVersionAt = now;
        if (posting.Status == PostingStatus.Draft)
        {
            posting.Status = PostingStatus.Active;
            posting.PublishedAt = now;
        }

        var credited = (await db.PostingCredits
                .Where(c => c.PostingId == posting.Id)
                .Select(c => new { c.CreditedUserId, c.ViaPostingId })
                .ToListAsync())
            .Select(c => (c.CreditedUserId, c.ViaPostingId))
            .ToHashSet();

        void Credit(Guid userId, CreditRole role, Guid via)
        {
            if (credited.Add((userId, via)))
            {
                db.PostingCredits.Add(new PostingCredit
                {
                    PostingId = posting.Id, CreditedUserId = userId, Role = role, ViaPostingId = via,
                });
            }
        }

        if (posting.PublisherId is { } publisherId)
        {
            Credit(publisherId, CreditRole.Publisher, posting.Id);
        }

        var accepted = await db.PostingCollaborators
            .Where(c => c.PostingId == posting.Id && c.Status == CollaboratorStatus.Accepted)
            .Select(c => c.UserId)
            .ToListAsync();
        foreach (var userId in accepted)
        {
            Credit(userId, CreditRole.Collaborator, posting.Id);
        }

        var parents = version.OriginPostingIds.Where(id => id != posting.Id).Distinct().ToList();
        if (parents.Count > 0)
        {
            var linked = await db.PostingLineages
                .Where(l => l.ChildPostingId == posting.Id)
                .Select(l => l.ParentPostingId)
                .ToListAsync();
            foreach (var parent in parents.Except(linked))
            {
                db.PostingLineages.Add(new PostingLineage { ChildPostingId = posting.Id, ParentPostingId = parent });
            }

            var inherited = await db.PostingCredits
                .Where(c => parents.Contains(c.PostingId))
                .OrderBy(c => c.Id)
                .ToListAsync();
            foreach (var credit in inherited)
            {
                Credit(credit.CreditedUserId, credit.Role, credit.ViaPostingId);
            }
        }

        await db.SaveChangesAsync();
    }

    /// <summary>The next version number for a posting.</summary>
    public static async Task<int> NextVersionNumber(TTRPGMakerDbContext db, Guid postingId) =>
        (await db.PostingVersions.Where(v => v.PostingId == postingId).MaxAsync(v => (int?)v.VersionNumber) ?? 0) + 1;
}
