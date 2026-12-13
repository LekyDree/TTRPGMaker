using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>The publishing steps shared by creating a posting, adding a version, and publishing a draft.</summary>
public static class PostingPublishing
{
    public const int MaxCollaborators = 50;

    /// <summary>The users named as collaborators (unique, existing, not the publisher), or an error message.</summary>
    public static async Task<(List<User> Users, string? Error)> FindCollaborators(
        TTRPGMakerDbContext db, Guid publisherId, List<string>? usernames)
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

    /// <summary>
    /// The formula checks: a 400 FormulaErrors if any formula has an error,
    /// a 409 ExternalReferences if formulas reference abilities that aren't
    /// included (until ?acknowledgeWarnings=true), otherwise null.
    /// </summary>
    public static ObjectResult? CheckFormulas(TakenSnapshot snapshot, bool acknowledgeWarnings)
    {
        List<FormulaProblem> errors;
        List<ExternalReference> external;

        if (snapshot.Definitions is not null)
        {
            (errors, external) = PublishChecks.CheckDefinitions(snapshot.Definitions);
        }
        else
        {
            errors = snapshot.CharacterErrors ?? new List<FormulaProblem>();
            external = new List<ExternalReference>();
        }

        if (errors.Count > 0)
        {
            return new BadRequestObjectResult(new PublishProblemResponse("FormulaErrors",
                "Some formulas have errors. Fix them before publishing.", FormulaErrors: errors));
        }

        if (external.Count > 0 && !acknowledgeWarnings)
        {
            return new ConflictObjectResult(new PublishProblemResponse("ExternalReferences",
                "Some formulas reference abilities that aren't included, so they won't work unless the downloader has them. " +
                "Resend with '?acknowledgeWarnings=true' to publish anyway.", ExternalReferences: external));
        }

        return null;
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
