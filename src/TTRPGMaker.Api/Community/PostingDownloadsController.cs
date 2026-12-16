using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Characters;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>
/// Downloading a posting: builds a new item of yours from one of its
/// versions. Everything downloaded remembers the posting it came from
/// (OriginPostingId), which is how lineage reaches later postings. A user's
/// first download of a posting counts towards its downloads; later ones
/// (other versions included) don't.
/// </summary>
[ApiController]
[Authorize]
public class PostingDownloadsController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly CharacterResolution _resolution;
    private readonly ActivityNotifier _notifier;
    private readonly Groups.ContentAccess _access;

    /// <summary>Postings this request counted a first download of, notified once the download is saved.</summary>
    private readonly List<Guid> _counted = new();

    public PostingDownloadsController(TTRPGMakerDbContext db, CharacterResolution resolution, ActivityNotifier notifier, Groups.ContentAccess access)
    {
        _db = db;
        _access = access;
        _resolution = resolution;
        _notifier = notifier;
    }

    /// <summary>
    /// Body: { "version": n (default latest), "packageId": ... (abilities only; null = your library) }.
    /// <para>Name clashes (an ability in the target package, or one of your
    /// packages) are a 409 NameConflict until resent with
    /// '?onNameConflict=Replace' or '?onNameConflict=Rename&amp;name=New name'.
    /// Replacing follows the same AbilityInUse / PackageInUse /
    /// UsedInDefaultCharacters (?defaultCharacters=) rules as elsewhere.</para>
    /// <para>Characters with a required or recommended package are a 409
    /// PackageRequired / PackageRecommended (with postingId) until resent with
    /// '?requiredPackage=Download' (download its latest version too),
    /// '?requiredPackageId=' (one of your packages), or, when only
    /// recommended, '?requiredPackage=Skip'. The character is linked to that
    /// package, and its abilities to the package's abilities of the same name.
    /// A downloaded package whose name you already use is a 409
    /// RequiredPackageNameConflict until '?requiredPackageName=' is sent (or
    /// your existing package is picked with '?requiredPackageId=').</para>
    /// </summary>
    [HttpPost("api/postings/{id:guid}/download")]
    public async Task<ActionResult<DownloadResponse>> Download(
        Guid id,
        DownloadRequest request,
        [FromQuery] DownloadNameConflictChoice? onNameConflict = null,
        [FromQuery] string? name = null,
        [FromQuery] DefaultCharacterChoice? defaultCharacters = null,
        [FromQuery] RequiredPackageChoice? requiredPackage = null,
        [FromQuery] Guid? requiredPackageId = null,
        [FromQuery] string? requiredPackageName = null)
    {
        var userId = User.RequireUserId();
        var posting = await _db.Postings.AsNoTracking()
            .Include(p => p.Tags)
            .FirstOrDefaultAsync(p => p.Id == id && p.Status == PostingStatus.Active);
        if (posting is null)
        {
            return NotFound();
        }

        var version = await _db.PostingVersions.AsNoTracking()
            .Where(v => v.PostingId == id && v.PublishedAt != null && v.Content != null
                && (request.Version == null || v.VersionNumber == request.Version))
            .OrderByDescending(v => v.VersionNumber)
            .FirstOrDefaultAsync();
        if (version is null)
        {
            return BadRequest("That version doesn't exist.");
        }

        if (name is not null && onNameConflict != DownloadNameConflictChoice.Rename)
        {
            return BadRequest("'name' goes with '?onNameConflict=Rename'.");
        }

        if (onNameConflict == DownloadNameConflictChoice.Rename && string.IsNullOrWhiteSpace(name))
        {
            return BadRequest("'?onNameConflict=Rename' needs the new name in '?name='.");
        }

        if (request.PackageId is not null && posting.Kind != PostingKind.Ability)
        {
            return BadRequest("'packageId' is only for downloading abilities.");
        }

        return posting.Kind switch
        {
            PostingKind.Ability => await DownloadAbility(userId, posting, version, request.PackageId, onNameConflict, name, defaultCharacters),
            PostingKind.Package => await DownloadPackage(userId, posting, version, onNameConflict, name),
            _ => await DownloadCharacter(userId, posting, version, onNameConflict, name, requiredPackage, requiredPackageId, requiredPackageName),
        };
    }

    // ----- Abilities -----

    private async Task<ActionResult<DownloadResponse>> DownloadAbility(
        Guid userId, Posting posting, PostingVersion version, Guid? packageId,
        DownloadNameConflictChoice? onNameConflict, string? newName, DefaultCharacterChoice? defaultCharacters)
    {
        var snapshot = PostingSnapshots.Deserialize<AbilitySnapshot>(version.Content!);

        // Into the library, one of your packages, or a group package you may add to.
        Groups.PackageAccess? target = null;
        if (packageId is { } targetId)
        {
            target = await _access.Package(targetId, userId);
            if (target is null)
            {
                return BadRequest("That package doesn't exist.");
            }

            if (!target.CanAdd)
            {
                return Groups.ContentAccess.NotAllowed();
            }
        }

        var abilityName = onNameConflict == DownloadNameConflictChoice.Rename ? newName!.Trim() : snapshot.Name;
        var nameError = FieldValidation.CheckText<AbilityDefinition>(_db, nameof(AbilityDefinition.Name), abilityName, "Name");
        if (nameError is not null)
        {
            return BadRequest(nameError);
        }

        AbilityDefinition? existing = null;
        if (packageId is { } pid)
        {
            existing = await _db.AbilityDefinitions.FirstOrDefaultAsync(a => a.PackageId == pid && a.Name == abilityName);
            if (existing is not null && !target!.SeesAbility(existing.Id))
            {
                return Conflict(new ConflictResponse("NameConflict",
                    $"That package already has an ability named '{abilityName}'. Resend with '?onNameConflict=Rename&name=New name'."));
            }

            if (existing is not null && onNameConflict == DownloadNameConflictChoice.Replace && !target!.CanDelete(existing.AddedById))
            {
                return Groups.ContentAccess.NotAllowed();
            }

            if (existing is not null && onNameConflict != DownloadNameConflictChoice.Replace)
            {
                return Conflict(new ConflictResponse("NameConflict",
                    $"That package already has an ability named '{abilityName}'. " +
                    "Resend with '?onNameConflict=Replace' or '?onNameConflict=Rename&name=New name'.", existing.Id));
            }

            if (existing is not null && await _db.AbilityInstances.AnyAsync(i => i.SourceId == existing.Id))
            {
                return Conflict(new ConflictResponse("AbilityInUse",
                    $"'{existing.Name}' can't be replaced while a character has it.", existing.Id));
            }
        }

        var replacedEntries = existing is null
            ? new List<DefaultCharacterAbility>()
            : await DefaultCharacterUsages.FindEntries(_db, existing.Id);
        var visibleUsages = replacedEntries.Where(e => target!.SeesDefaultCharacter(e.DefaultCharacterId)).ToList();
        if (visibleUsages.Count > 0 && defaultCharacters is null)
        {
            return Conflict(new ConflictResponse("UsedInDefaultCharacters",
                "The ability to be replaced is used in one or more default characters. " +
                "Resend with '?defaultCharacters=Remove' or '?defaultCharacters=ReplaceWithMoved' to continue.",
                existing!.Id, DefaultCharacterUsages.ToUsages(visibleUsages)));
        }

        var ability = BuildAbility(snapshot, abilityName, userId, posting.Id);
        ability.OwnerId = target is null ? userId : target.Package.OwnerId;
        ability.AddedById = userId;
        ability.PackageId = existing is null ? packageId : null; // placed after the old one is gone
        ability.Tags = posting.Tags.Select(t => new AbilityDefinitionTag { TagId = t.TagId }).ToList();

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            _db.AbilityDefinitions.Add(ability);
            await _db.SaveChangesAsync();

            if (existing is not null)
            {
                if (defaultCharacters == DefaultCharacterChoice.ReplaceWithMoved)
                {
                    foreach (var entry in replacedEntries)
                    {
                        entry.AbilityId = ability.Id;
                    }
                }
                else
                {
                    _db.DefaultCharacterAbilities.RemoveRange(replacedEntries);
                }

                await _db.SaveChangesAsync();
                _db.AbilityDefinitions.Remove(existing);
                await _db.SaveChangesAsync();

                ability.PackageId = packageId;
                await _db.SaveChangesAsync();
            }

            await RecordDownload(posting.Id, userId);
            await transaction.CommitAsync();
            await NotifyDownloads(userId);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation() || ex.IsForeignKeyViolation())
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while downloading. Please try again."));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while downloading. Please try again."));
        }

        return Created($"/api/abilities/{ability.Id}",
            new DownloadResponse(PostingKind.Ability, ability.Id, ability.Name, version.VersionNumber, ability.PackageId));
    }

    private static AbilityDefinition BuildAbility(AbilitySnapshot snapshot, string name, Guid userId, Guid originId) => new()
    {
        OwnerId = userId,
        Name = name,
        Description = snapshot.Description,
        OriginPostingId = originId,
        Attributes = snapshot.Attributes.Select((a, i) => new AttributeDefinition
        {
            Name = a.Name,
            Description = a.Description,
            Type = a.Type,
            DefaultValue = a.Formula is null ? a.Value : null,
            Formula = a.Formula,
            IsDisplayedInCard = a.IsDisplayedInCard,
            DisplayOrder = i + 1,
            EnumOptions = a.EnumOptions.Select((o, j) => new EnumOption { Value = o, DisplayOrder = j + 1 }).ToList(),
        }).ToList(),
    };

    // ----- Packages -----

    private async Task<ActionResult<DownloadResponse>> DownloadPackage(
        Guid userId, Posting posting, PostingVersion version, DownloadNameConflictChoice? onNameConflict, string? newName)
    {
        var snapshot = PostingSnapshots.Deserialize<PackageSnapshot>(version.Content!);
        var packageName = onNameConflict == DownloadNameConflictChoice.Rename ? newName!.Trim() : snapshot.Name;
        var nameError = FieldValidation.CheckText<Package>(_db, nameof(Package.Name), packageName, "Name");
        if (nameError is not null)
        {
            return BadRequest(nameError);
        }

        var existing = await _db.Packages.FirstOrDefaultAsync(p => p.OwnerId == userId && p.GroupId == null && p.Name == packageName);
        if (existing is not null && onNameConflict != DownloadNameConflictChoice.Replace)
        {
            return Conflict(new ConflictResponse("NameConflict",
                $"You already have a package named '{packageName}'. " +
                "Resend with '?onNameConflict=Replace' or '?onNameConflict=Rename&name=New name'.",
                ConflictingPackageId: existing.Id));
        }

        var (package, error) = await BuildPackage(snapshot, packageName, userId, posting.Id);
        if (error is not null)
        {
            return BadRequest(error);
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            if (existing is not null)
            {
                _db.Packages.Remove(existing);
                await _db.SaveChangesAsync();
            }

            _db.Packages.Add(package!);
            await _db.SaveChangesAsync();
            await RecordDownload(posting.Id, userId);
            await transaction.CommitAsync();
            await NotifyDownloads(userId);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation() || ex.IsForeignKeyViolation())
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while downloading. Please try again."));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while downloading. Please try again."));
        }

        return Created($"/api/packages/{package!.Id}",
            new DownloadResponse(PostingKind.Package, package.Id, package.Name, version.VersionNumber, package.Id));
    }

    /// <summary>The package with its abilities (and their tags) and default characters, not yet added to the context.</summary>
    private async Task<(Package? Package, string? Error)> BuildPackage(PackageSnapshot snapshot, string name, Guid userId, Guid originId)
    {
        var (tags, tagError) = await TagStore.GetOrCreate(_db, snapshot.Abilities.SelectMany(a => a.Tags ?? new List<string>()).Distinct());
        if (tagError is not null)
        {
            return (null, tagError);
        }

        var tagIds = tags.ToDictionary(t => t.Name, t => t.Id);
        var package = new Package { OwnerId = userId, Name = name, Description = snapshot.Description, OriginPostingId = originId };

        var abilities = new Dictionary<string, AbilityDefinition>(StringComparer.Ordinal);
        foreach (var source in snapshot.Abilities)
        {
            var ability = BuildAbility(source, source.Name, userId, originId);
            ability.Package = package;
            ability.Tags = (source.Tags ?? new List<string>())
                .Select(TagNames.Normalize).Where(tagIds.ContainsKey).Distinct()
                .Select(t => new AbilityDefinitionTag { TagId = tagIds[t] }).ToList();
            abilities[source.Name] = ability;
            package.AbilityDefinitions.Add(ability);
        }

        var templateOrder = 0;
        foreach (var source in snapshot.DefaultCharacters)
        {
            var template = new DefaultCharacter { Package = package, Name = source.Name, Description = source.Description, DisplayOrder = ++templateOrder };
            var categories = new Dictionary<string, DefaultCharacterCategory>(StringComparer.Ordinal);
            var categoryOrder = 0;
            foreach (var categoryName in source.Categories)
            {
                var category = new DefaultCharacterCategory { DefaultCharacter = template, Name = categoryName, DisplayOrder = ++categoryOrder };
                categories[categoryName] = category;
                template.Categories.Add(category);
            }

            var positions = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var entry in source.Abilities)
            {
                if (!abilities.TryGetValue(entry.AbilityName, out var ability))
                {
                    continue;
                }

                var group = entry.Category ?? "";
                positions[group] = positions.GetValueOrDefault(group) + 1;
                template.Abilities.Add(new DefaultCharacterAbility
                {
                    DefaultCharacter = template,
                    Ability = ability,
                    Category = entry.Category is { } c && categories.TryGetValue(c, out var category) ? category : null,
                    DisplayOrder = positions[group],
                });
            }

            package.DefaultCharacters.Add(template);
        }

        return (package, null);
    }

    // ----- Characters -----

    private async Task<ActionResult<DownloadResponse>> DownloadCharacter(
        Guid userId, Posting posting, PostingVersion version,
        DownloadNameConflictChoice? onNameConflict, string? newName,
        RequiredPackageChoice? requiredPackage, Guid? requiredPackageId, string? requiredPackageName)
    {
        if (onNameConflict == DownloadNameConflictChoice.Replace)
        {
            return BadRequest("Character names don't have to be unique, so there's nothing to replace.");
        }

        var snapshot = PostingSnapshots.Deserialize<CharacterSnapshot>(version.Content!);
        var characterName = onNameConflict == DownloadNameConflictChoice.Rename ? newName!.Trim() : snapshot.Name;
        var nameError = FieldValidation.CheckText<Character>(_db, nameof(Character.Name), characterName, "Name");
        if (nameError is not null)
        {
            return BadRequest(nameError);
        }

        if (requiredPackageId is not null && requiredPackage is not null)
        {
            return BadRequest("Send either '?requiredPackage=' or '?requiredPackageId=', not both.");
        }

        if (requiredPackageName is not null && requiredPackage != RequiredPackageChoice.Download)
        {
            return BadRequest("'requiredPackageName' goes with '?requiredPackage=Download'.");
        }

        Guid? linkedPackageId = null;
        Package? downloadedPackage = null;
        Guid? packagePostingId = null;
        var requirement = version.RequiredPackagePostingId is null ? null : version.PackageRequirement;

        if (requiredPackageId is { } chosen)
        {
            if (!await _db.Packages.AnyAsync(p => p.Id == chosen && p.OwnerId == userId && p.GroupId == null))
            {
                return BadRequest("That package doesn't exist.");
            }

            linkedPackageId = chosen;
        }
        else if (requirement is null)
        {
            if (requiredPackage == RequiredPackageChoice.Download)
            {
                return BadRequest("This character doesn't point at a package.");
            }
        }
        else if (requiredPackage is null)
        {
            var required = requirement == PackageRequirement.Require;
            return Conflict(new ConflictResponse(
                required ? "PackageRequired" : "PackageRecommended",
                (required ? "This character needs its package. " : "This character recommends its package. ") +
                "Resend with '?requiredPackage=Download' to download it too, or '?requiredPackageId=' to use one of yours" +
                (required ? "." : ", or '?requiredPackage=Skip' to go without."),
                PostingId: version.RequiredPackagePostingId));
        }
        else if (requiredPackage == RequiredPackageChoice.Skip)
        {
            if (requirement == PackageRequirement.Require)
            {
                return BadRequest("This character needs its package: download it with '?requiredPackage=Download' or pick one of yours with '?requiredPackageId='.");
            }
        }
        else
        {
            packagePostingId = version.RequiredPackagePostingId;
            var packageVersion = await _db.PostingVersions.AsNoTracking()
                .Where(v => v.PostingId == packagePostingId && v.PublishedAt != null && v.Content != null
                    && v.Posting.Status == PostingStatus.Active)
                .OrderByDescending(v => v.VersionNumber)
                .FirstOrDefaultAsync();
            if (packageVersion is null)
            {
                return Conflict(new ConflictResponse("RequiredPackageUnavailable",
                    "The package posting this character points at was deleted. Pick one of yours with '?requiredPackageId=' instead.",
                    PostingId: packagePostingId));
            }

            var packageSnapshot = PostingSnapshots.Deserialize<PackageSnapshot>(packageVersion.Content!);
            var packageName = requiredPackageName?.Trim() ?? packageSnapshot.Name;
            var packageNameError = FieldValidation.CheckText<Package>(_db, nameof(Package.Name), packageName, "Package name");
            if (packageNameError is not null)
            {
                return BadRequest(packageNameError);
            }

            var clash = await _db.Packages.FirstOrDefaultAsync(p => p.OwnerId == userId && p.GroupId == null && p.Name == packageName);
            if (clash is not null)
            {
                return Conflict(new ConflictResponse("RequiredPackageNameConflict",
                    $"You already have a package named '{packageName}'. Resend with '?requiredPackageId=' to use yours, " +
                    "or '?requiredPackage=Download&requiredPackageName=New name' to download it under another name.",
                    ConflictingPackageId: clash.Id, PostingId: packagePostingId));
            }

            var (package, error) = await BuildPackage(packageSnapshot, packageName, userId, packagePostingId!.Value);
            if (error is not null)
            {
                return BadRequest(error);
            }

            downloadedPackage = package;
        }

        // The package's abilities, by name, so the character's abilities can point back at them.
        var sources = new Dictionary<string, AbilityDefinition>(StringComparer.Ordinal);
        if (downloadedPackage is not null)
        {
            foreach (var ability in downloadedPackage.AbilityDefinitions)
            {
                sources[ability.Name] = ability;
            }
        }
        else if (linkedPackageId is { } linked)
        {
            foreach (var ability in await _db.AbilityDefinitions.Where(a => a.PackageId == linked).ToListAsync())
            {
                sources[ability.Name] = ability;
            }
        }

        var character = new Character
        {
            OwnerId = userId,
            Name = characterName,
            OriginPostingId = posting.Id,
            PackageId = linkedPackageId,
            Package = downloadedPackage,
        };

        var categories = new Dictionary<string, CharacterCategory>(StringComparer.Ordinal);
        var categoryOrder = 0;
        foreach (var categoryName in snapshot.Categories)
        {
            var category = new CharacterCategory { Character = character, Name = categoryName, DisplayOrder = ++categoryOrder };
            categories[categoryName] = category;
            character.Categories.Add(category);
        }

        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var source in snapshot.Abilities)
        {
            var group = source.Category ?? "";
            positions[group] = positions.GetValueOrDefault(group) + 1;
            character.Abilities.Add(new AbilityInstance
            {
                Character = character,
                Category = source.Category is { } c && categories.TryGetValue(c, out var category) ? category : null,
                Source = sources.GetValueOrDefault(source.Name),
                OriginPostingId = posting.Id,
                Name = source.Name,
                Description = source.Description,
                DisplayOrder = positions[group],
                Attributes = source.Attributes.Select((a, i) => new AttributeInstance
                {
                    Name = a.Name,
                    Description = a.Description,
                    Type = a.Type,
                    Value = a.Formula is null ? a.Value : null,
                    Formula = a.Formula,
                    IsDisplayedInCard = a.IsDisplayedInCard,
                    DisplayOrder = i + 1,
                    EnumOptions = a.EnumOptions.Select((o, j) => new EnumInstanceOption { Value = o, DisplayOrder = j + 1 }).ToList(),
                }).ToList(),
            });
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            _db.Characters.Add(character);
            await _db.SaveChangesAsync();
            await RecordDownload(posting.Id, userId);
            if (packagePostingId is { } packagePosting)
            {
                await RecordDownload(packagePosting, userId);
            }

            await transaction.CommitAsync();
            await NotifyDownloads(userId);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation() || ex.IsForeignKeyViolation())
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while downloading. Please try again."));
        }

        if (character.Abilities.Count > 0)
        {
            await _resolution.RecomputeAsync(character.Id);
        }

        return Created($"/api/characters/{character.Id}",
            new DownloadResponse(PostingKind.Character, character.Id, character.Name, version.VersionNumber, character.PackageId));
    }

    /// <summary>Counts the user's first download of a posting (in the caller's transaction).</summary>
    private async Task RecordDownload(Guid postingId, Guid userId)
    {
        var added = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"PostingDownloads\" (\"UserId\", \"PostingId\") VALUES ({userId}, {postingId}) ON CONFLICT (\"UserId\", \"PostingId\") DO NOTHING");
        if (added > 0)
        {
            await _db.Postings.Where(p => p.Id == postingId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.DownloadCount, p => p.DownloadCount + 1));
            _counted.Add(postingId);
        }
    }

    /// <summary>Tells the publishers about first downloads, after the download has committed.</summary>
    private async Task NotifyDownloads(Guid userId)
    {
        foreach (var postingId in _counted)
        {
            await _notifier.PostingActivity(NotificationType.PostingDownloaded, postingId, userId);
        }

        _counted.Clear();
    }
}
