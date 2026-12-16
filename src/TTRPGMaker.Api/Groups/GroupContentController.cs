using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Api.Packages;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Groups;

/// <summary>
/// A group's packages, its rules, and the visibility and use settings of
/// packages, abilities and default characters. Rules and settings are
/// Player Selection Pattern settings that only GMs see and change.
/// </summary>
[ApiController]
[Authorize]
public class GroupContentController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly ContentAccess _access;

    public GroupContentController(TTRPGMakerDbContext db, ContentAccess access)
    {
        _db = db;
        _access = access;
    }

    // ----- Packages -----

    /// <summary>The group's packages you can see, by name.</summary>
    [HttpGet("api/groups/{groupId:guid}/packages")]
    public async Task<ActionResult<List<PackageResponse>>> Packages(Guid groupId)
    {
        var userId = User.RequireUserId();
        var viewer = await _access.Viewer(groupId, userId);
        if (viewer is null)
        {
            return NotFound();
        }

        var packages = await _db.Packages.AsNoTracking().Where(p => p.GroupId == groupId).OrderBy(p => p.Name).ToListAsync();
        var responses = new List<PackageResponse>();
        foreach (var package in packages)
        {
            if (await _access.For(package, userId, viewer) is { } access)
            {
                responses.Add(await PackageQueries.Response(_db, access));
            }
        }

        return responses;
    }

    /// <summary>
    /// { name, description? }: adds a new package to the group, owned by you.
    /// GMs, and players the AddPackages rule allows. Names are unique in the group.
    /// </summary>
    [HttpPost("api/groups/{groupId:guid}/packages")]
    public async Task<ActionResult<PackageResponse>> CreatePackage(Guid groupId, CreatePackageRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest("Name is required.");
        }

        var error = FieldValidation.FirstError(
            FieldValidation.CheckText<Package>(_db, nameof(Package.Name), request.Name, "Name"),
            FieldValidation.CheckText<Package>(_db, nameof(Package.Description), request.Description, "Description"));
        if (error is not null)
        {
            return BadRequest(error);
        }

        var userId = User.RequireUserId();
        var viewer = await _access.Viewer(groupId, userId);
        if (viewer is null)
        {
            return NotFound();
        }

        if (viewer.Restricted(SelectionKind.AddPackages))
        {
            return ContentAccess.NotAllowed();
        }

        if (await _db.Packages.AnyAsync(p => p.GroupId == groupId && p.Name == request.Name))
        {
            return Conflict(NameTaken(request.Name));
        }

        var package = new Package { OwnerId = userId, GroupId = groupId, Name = request.Name, Description = request.Description };
        _db.Packages.Add(package);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(NameTaken(request.Name));
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return NotFound(); // the group was deleted
        }

        var access = (await _access.Package(package.Id, userId))!;
        return Created($"/api/packages/{package.Id}", await PackageQueries.Response(_db, access));
    }

    // ----- Rules -----

    /// <summary>Every group rule. GMs.</summary>
    [HttpGet("api/groups/{groupId:guid}/rules")]
    public async Task<ActionResult<GroupRulesResponse>> Rules(Guid groupId)
    {
        if (await RequireGm(groupId) is { } problem)
        {
            return problem;
        }

        return new GroupRulesResponse(
            await Selections.Response(_db, groupId, SelectionKind.AddPackages, null),
            await Selections.Response(_db, groupId, SelectionKind.AddPackageContent, null),
            await Selections.Response(_db, groupId, SelectionKind.ModifyPackageContent, null),
            await Selections.Response(_db, groupId, SelectionKind.DeletePackageContent, null),
            await Selections.Response(_db, groupId, SelectionKind.ModifyOwnPackages, null));
    }

    /// <summary>What the rules let you do. Any member.</summary>
    [HttpGet("api/groups/{groupId:guid}/rules/me")]
    public async Task<ActionResult<MyRulesResponse>> MyRules(Guid groupId)
    {
        var viewer = await _access.Viewer(groupId, User.RequireUserId());
        if (viewer is null)
        {
            return NotFound();
        }

        return new MyRulesResponse(
            !viewer.Restricted(SelectionKind.AddPackages),
            !viewer.Restricted(SelectionKind.AddPackageContent),
            !viewer.Restricted(SelectionKind.ModifyPackageContent),
            !viewer.Restricted(SelectionKind.DeletePackageContent),
            !viewer.Restricted(SelectionKind.ModifyOwnPackages));
    }

    [HttpGet("api/groups/{groupId:guid}/rules/{rule}")]
    public async Task<ActionResult<SelectionResponse>> Rule(Guid groupId, GroupRule rule)
    {
        if (await RequireGm(groupId) is { } problem)
        {
            return problem;
        }

        return await Selections.Response(_db, groupId, (SelectionKind)rule, null);
    }

    /// <summary>Sets one rule (see SelectionRequest). GMs. "Restricted" players aren't allowed.</summary>
    [HttpPut("api/groups/{groupId:guid}/rules/{rule}")]
    public Task<ActionResult<SelectionResponse>> SetRule(Guid groupId, GroupRule rule, SelectionRequest request) =>
        Set(groupId, (SelectionKind)rule, null, request);

    // ----- Item settings -----

    /// <summary>Who the package is hidden from. GMs; group packages only.</summary>
    [HttpGet("api/packages/{id:guid}/visibility")]
    public Task<ActionResult<SelectionResponse>> PackageVisibility(Guid id) => GetPackageSetting(id, SelectionKind.PackageVisibility);

    [HttpPut("api/packages/{id:guid}/visibility")]
    public Task<ActionResult<SelectionResponse>> SetPackageVisibility(Guid id, SelectionRequest request) =>
        SetPackageSetting(id, SelectionKind.PackageVisibility, request);

    /// <summary>Who can't use the package (make characters from it, or add its abilities to characters). GMs.</summary>
    [HttpGet("api/packages/{id:guid}/use")]
    public Task<ActionResult<SelectionResponse>> PackageUse(Guid id) => GetPackageSetting(id, SelectionKind.PackageUse);

    [HttpPut("api/packages/{id:guid}/use")]
    public Task<ActionResult<SelectionResponse>> SetPackageUse(Guid id, SelectionRequest request) =>
        SetPackageSetting(id, SelectionKind.PackageUse, request);

    /// <summary>Who the ability is hidden from (also in default characters). GMs.</summary>
    [HttpGet("api/abilities/{id:guid}/visibility")]
    public async Task<ActionResult<SelectionResponse>> AbilityVisibility(Guid id)
    {
        var (groupId, problem) = await ItemGroup(id, AbilityGroup, _access.CheckAbility);
        return problem is null ? await Selections.Response(_db, groupId, SelectionKind.AbilityVisibility, id) : problem;
    }

    [HttpPut("api/abilities/{id:guid}/visibility")]
    public async Task<ActionResult<SelectionResponse>> SetAbilityVisibility(Guid id, SelectionRequest request)
    {
        var (groupId, problem) = await ItemGroup(id, AbilityGroup, _access.CheckAbility);
        return problem is null ? await Set(groupId, SelectionKind.AbilityVisibility, id, request) : problem;
    }

    /// <summary>Who the default character is hidden from. GMs.</summary>
    [HttpGet("api/default-characters/{id:guid}/visibility")]
    public async Task<ActionResult<SelectionResponse>> DefaultCharacterVisibility(Guid id)
    {
        var (groupId, problem) = await ItemGroup(id, TemplateGroup, _access.CheckDefaultCharacter);
        return problem is null ? await Selections.Response(_db, groupId, SelectionKind.DefaultCharacterVisibility, id) : problem;
    }

    [HttpPut("api/default-characters/{id:guid}/visibility")]
    public async Task<ActionResult<SelectionResponse>> SetDefaultCharacterVisibility(Guid id, SelectionRequest request)
    {
        var (groupId, problem) = await ItemGroup(id, TemplateGroup, _access.CheckDefaultCharacter);
        return problem is null ? await Set(groupId, SelectionKind.DefaultCharacterVisibility, id, request) : problem;
    }

    // ----- Helpers -----

    private async Task<ActionResult<SelectionResponse>> GetPackageSetting(Guid id, SelectionKind kind)
    {
        var access = await _access.Package(id, User.RequireUserId());
        if (access is null)
        {
            return NotFound();
        }

        if (access.Package.GroupId is not { } groupId)
        {
            return NotInGroup();
        }

        return access.CanManageSettings ? await Selections.Response(_db, groupId, kind, id) : GroupAccess.NotGm();
    }

    private async Task<ActionResult<SelectionResponse>> SetPackageSetting(Guid id, SelectionKind kind, SelectionRequest request)
    {
        var access = await _access.Package(id, User.RequireUserId());
        if (access is null)
        {
            return NotFound();
        }

        if (access.Package.GroupId is not { } groupId)
        {
            return NotInGroup();
        }

        return access.CanManageSettings ? await Set(groupId, kind, id, request) : GroupAccess.NotGm();
    }

    /// <summary>Replaces a setting with the group locked, re-checking that the caller is a GM.</summary>
    private async Task<ActionResult<SelectionResponse>> Set(Guid groupId, SelectionKind kind, Guid? subjectId, SelectionRequest request)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        if (await GroupAccess.Lock(_db, groupId) is null)
        {
            return NotFound();
        }

        if (await RequireGm(groupId) is { } problem)
        {
            return problem;
        }

        var error = await Selections.Apply(_db, groupId, kind, subjectId, request);
        if (error is not null)
        {
            return BadRequest(error);
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return NotFound(); // the item or a role was deleted meanwhile
        }

        await transaction.CommitAsync();
        return await Selections.Response(_db, groupId, kind, subjectId);
    }

    private async Task<ActionResult?> RequireGm(Guid groupId)
    {
        var member = await GroupAccess.Membership(_db, groupId, User.RequireUserId());
        if (member is null)
        {
            return NotFound();
        }

        return member.Role == GroupRole.Gm ? null : GroupAccess.NotGm();
    }

    /// <summary>The item's group, once the caller is known to see it (404), it's in a group (400) and they're a GM (403).</summary>
    private async Task<(Guid GroupId, ActionResult? Problem)> ItemGroup(
        Guid id, Func<Guid, Task<Guid?>> findGroup, Func<Guid, Guid, Need, Task<ActionResult?>> check)
    {
        var userId = User.RequireUserId();
        if (await check(id, userId, Need.View) is { } hidden)
        {
            return (default, hidden);
        }

        if (await findGroup(id) is not { } groupId)
        {
            return (default, NotInGroup());
        }

        return (groupId, await check(id, userId, Need.Settings));
    }

    private Task<Guid?> AbilityGroup(Guid id) =>
        _db.AbilityDefinitions.Where(a => a.Id == id).Select(a => a.Package == null ? null : a.Package.GroupId).FirstOrDefaultAsync();

    private Task<Guid?> TemplateGroup(Guid id) =>
        _db.DefaultCharacters.Where(d => d.Id == id).Select(d => d.Package.GroupId).FirstOrDefaultAsync();

    private BadRequestObjectResult NotInGroup() => BadRequest("Only packages in a group, and what's in them, have visibility and use settings.");

    private static ConflictResponse NameTaken(string name) =>
        new("NameConflict", $"This group already has a package named '{name}'.");
}
