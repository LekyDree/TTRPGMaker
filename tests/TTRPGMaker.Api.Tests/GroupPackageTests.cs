using TTRPGMaker.Api.Tests.Infrastructure;
using Xunit;
using static System.Net.HttpStatusCode;

namespace TTRPGMaker.Api.Tests;

public class GroupPackageTests : ApiTest
{
    public GroupPackageTests(ApiFactory factory) : base(factory)
    {
    }

    private static async Task<string> NewGroup(ApiClient owner) =>
        (await owner.Post("/api/groups", new { name = "The Table" })).Expect(Created).Id;

    private static async Task Join(ApiClient gm, ApiClient user, string groupId)
    {
        var code = (await gm.Post($"/api/groups/{groupId}/invite-codes")).Expect(Created).S("code")!;
        (await user.Post($"/api/invite-codes/{code}/accept")).Expect(OK);
    }

    private static async Task<string> NewPackage(ApiClient api, string groupId, string name = "Core") =>
        (await api.Post($"/api/groups/{groupId}/packages", new { name })).Expect(Created).Id;

    private static async Task<string> NewAbility(ApiClient api, string packageId, string name) =>
        (await api.Post("/api/abilities", new { name, packageId })).Expect(Created).Id;

    /// <summary>Sets a rule to "nobody is restricted" (everyone may).</summary>
    private static Task<ApiResponse> AllowAll(ApiClient gm, string groupId, string rule) =>
        gm.Put($"/api/groups/{groupId}/rules/{rule}", new { mode = "Nobody" });

    private static Task<ApiResponse> HideFrom(ApiClient gm, string path, params string[] userIds) =>
        gm.Put(path, new { mode = "Players", restrictedPlayerIds = userIds });

    [Fact]
    public async Task Group_packages_follow_the_add_rule_and_only_gms_rename_them()
    {
        var gm = await NewUser();
        var player = await NewUser();
        var stranger = await NewUser();
        var group = await NewGroup(gm);
        await Join(gm, player, group);

        var core = (await gm.Post($"/api/groups/{group}/packages", new { name = "Core", description = "Rules" })).Expect(Created);
        Assert.Equal(group, core.S("groupId"));
        Assert.Equal(gm.Username, core["owner"].S("username"));
        Assert.True(core["access"]!["canManageSettings"]!.GetValue<bool>());
        (await gm.Post($"/api/groups/{group}/packages", new { name = "Core" })).Expect(Conflict);

        // Group packages aren't in the personal list, and only members see them.
        Assert.DoesNotContain(core.Id, (await gm.Get("/api/packages")).Expect(OK).Array.Select(p => p.S("id")));
        (await stranger.Get($"/api/packages/{core.Id}")).Expect(NotFound);
        (await stranger.Get($"/api/groups/{group}/packages")).Expect(NotFound);
        (await stranger.Post($"/api/groups/{group}/packages", new { name = "Mine" })).Expect(NotFound);

        // Players can't add packages by default.
        Assert.False((await player.Get($"/api/groups/{group}/rules/me")).Expect(OK)["addPackages"]!.GetValue<bool>());
        Assert.Equal("NotAllowed", (await player.Post($"/api/groups/{group}/packages", new { name = "Homebrew" })).Expect(Forbidden).Code);
        Assert.Equal("NotGm", (await player.Get($"/api/groups/{group}/rules")).Expect(Forbidden).Code);
        Assert.Equal("NotGm", (await AllowAll(player, group, "AddPackages")).Expect(Forbidden).Code);
        Assert.Equal("Nobody", (await AllowAll(gm, group, "AddPackages")).Expect(OK).S("mode"));
        var homebrew = (await player.Post($"/api/groups/{group}/packages", new { name = "Homebrew" })).Expect(Created);
        Assert.Equal(new[] { "Core", "Homebrew" }, (await player.Get($"/api/groups/{group}/packages")).Expect(OK).Names);

        // Only GMs change a group package's name or description, even its owner can't.
        Assert.False(homebrew["access"]!["canRename"]!.GetValue<bool>());
        Assert.Equal("NotAllowed", (await player.Patch($"/api/packages/{homebrew.Id}", new { name = "Mine" })).Expect(Forbidden).Code);
        Assert.Equal("Brew", (await gm.Patch($"/api/packages/{homebrew.Id}", new { name = "Brew" })).Expect(OK).S("name"));
        (await gm.Patch($"/api/packages/{homebrew.Id}", new { name = "Core" })).Expect(Conflict);

        // A personal package may share a group package's name.
        (await gm.Post("/api/packages", new { name = "Core" })).Expect(Created);

        // Settings are GM-only, and only for group packages.
        (await player.Get($"/api/packages/{core.Id}/visibility")).Expect(Forbidden);
        var personal = (await gm.Post("/api/packages", new { name = "Mine" })).Expect(Created).Id;
        (await gm.Get($"/api/packages/{personal}/visibility")).Expect(BadRequest);
        Assert.Equal("Nobody", (await gm.Get($"/api/packages/{core.Id}/use")).Expect(OK).S("mode"));
    }

    [Fact]
    public async Task Content_rules_cover_adding_modifying_and_deleting_abilities_and_templates()
    {
        var gm = await NewUser();
        var player = await NewUser();
        var group = await NewGroup(gm);
        await Join(gm, player, group);
        var core = await NewPackage(gm, group);
        var fireball = await NewAbility(gm, core, "Fireball");

        // Players see the content but can't change it by default.
        (await player.Get($"/api/abilities/{fireball}")).Expect(OK);
        Assert.Equal(new[] { "Fireball" }, (await player.Get($"/api/abilities?packageIds={core}")).Expect(OK).Names);
        Assert.Equal("NotAllowed", (await player.Post("/api/abilities", new { name = "Frost", packageId = core })).Expect(Forbidden).Code);
        (await player.Post($"/api/packages/{core}/default-characters", new { name = "Wizard" })).Expect(Forbidden);
        (await player.Patch($"/api/abilities/{fireball}", new { description = "Hot" })).Expect(Forbidden);
        (await player.Post($"/api/abilities/{fireball}/attributes", new { name = "Damage", type = "Number", isDisplayedInCard = true })).Expect(Forbidden);
        (await player.Delete($"/api/abilities/{fireball}")).Expect(Forbidden);

        // Allowed to add: the ability belongs to the package's owner, but the
        // player added it and can always change and delete it.
        (await AllowAll(gm, group, "AddPackageContent")).Expect(OK);
        var frost = (await player.Post("/api/abilities", new { name = "Frost", packageId = core })).Expect(Created);
        Assert.Equal(player.UserId, frost.S("addedById"));
        (await player.Patch($"/api/abilities/{frost.Id}", new { description = "Cold" })).Expect(OK);
        await player.AddAttribute(frost.Id, "Damage", "Number", "4");
        var wizard = (await player.Post($"/api/packages/{core}/default-characters", new { name = "Wizard" })).Expect(Created);
        Assert.Equal(player.UserId, wizard.S("addedById"));
        (await player.Post($"/api/default-characters/{wizard.Id}/abilities", new { abilityId = fireball })).Expect(Created);
        (await player.Patch($"/api/abilities/{fireball}", new { description = "Hot" })).Expect(Forbidden);

        // Modify and delete rules open up everything else.
        (await AllowAll(gm, group, "ModifyPackageContent")).Expect(OK);
        (await player.Patch($"/api/abilities/{fireball}", new { description = "Hot" })).Expect(OK);
        (await player.Delete($"/api/abilities/{fireball}?removeFromDefaultCharacters=true")).Expect(Forbidden);
        (await AllowAll(gm, group, "DeletePackageContent")).Expect(OK);
        (await player.Delete($"/api/abilities/{fireball}?removeFromDefaultCharacters=true")).Expect(NoContent);

        var mine = (await player.Get($"/api/groups/{group}/rules/me")).Expect(OK);
        Assert.True(mine["addPackageContent"]!.GetValue<bool>());
        Assert.False(mine["addPackages"]!.GetValue<bool>());
        Assert.True(mine["modifyOwnPackages"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Hidden_content_is_invisible_to_the_players_it_is_hidden_from()
    {
        var gm = await NewUser();
        var alice = await NewUser();
        var bob = await NewUser();
        var group = await NewGroup(gm);
        await Join(gm, alice, group);
        await Join(gm, bob, group);
        var core = await NewPackage(gm, group);
        var fireball = await NewAbility(gm, core, "Fireball");
        var secret = await NewAbility(gm, core, "Secret");
        var tpl = (await gm.Post($"/api/packages/{core}/default-characters", new { name = "Wizard" })).Expect(Created).Id;
        var fireEntry = (await gm.Post($"/api/default-characters/{tpl}/abilities", new { abilityId = fireball })).Expect(Created).Id;
        var secretEntry = (await gm.Post($"/api/default-characters/{tpl}/abilities", new { abilityId = secret })).Expect(Created).Id;

        // Hiding from one player turns "new players" on automatically.
        var hidden = (await HideFrom(gm, $"/api/abilities/{secret}/visibility", alice.UserId)).Expect(OK);
        Assert.True(hidden["newPlayersRestricted"]!.GetValue<bool>());
        Assert.Equal(2, hidden.Body.A("players").Count);

        (await alice.Get($"/api/abilities/{secret}")).Expect(NotFound);
        (await alice.Get($"/api/abilities/{secret}/visibility")).Expect(NotFound);
        Assert.Equal(new[] { "Fireball" }, (await alice.Get($"/api/abilities?packageIds={core}")).Expect(OK).Names);
        Assert.Equal(1, (await alice.Get($"/api/packages/{core}")).Expect(OK).Body.I("abilityCount"));
        var aliceSheet = (await alice.Get($"/api/default-characters/{tpl}")).Expect(OK);
        Assert.Single(aliceSheet.Body.A("uncategorizedAbilities"));
        (await alice.Get($"/api/default-characters/{tpl}/abilities/{secretEntry}")).Expect(NotFound);
        Assert.Equal(2, (await bob.Get($"/api/packages/{core}")).Expect(OK).Body.I("abilityCount"));
        Assert.Equal(2, (await gm.Get($"/api/packages/{core}")).Expect(OK).Body.I("abilityCount"));

        // A newcomer gets the "new players" side.
        var carol = await NewUser();
        await Join(gm, carol, group);
        (await carol.Get($"/api/abilities/{secret}")).Expect(NotFound);

        // Reordering with something hidden: list what you see, hidden entries keep their place.
        (await AllowAll(gm, group, "ModifyPackageContent")).Expect(OK);
        var extra = await NewAbility(gm, core, "Extra");
        var extraEntry = (await gm.Post($"/api/default-characters/{tpl}/abilities", new { abilityId = extra })).Expect(Created).Id;
        (await alice.Put($"/api/default-characters/{tpl}/abilities/order", new { categoryId = (string?)null, ids = new[] { extraEntry, fireEntry } })).Expect(OK);
        var order = (await gm.Get($"/api/default-characters/{tpl}")).Expect(OK).Body.A("uncategorizedAbilities").Select(e => e.S("abilityName"));
        Assert.Equal(new[] { "Extra", "Secret", "Fireball" }, order);
        (await alice.Put($"/api/default-characters/{tpl}/abilities/order", new { categoryId = (string?)null, ids = new[] { extraEntry, fireEntry, secretEntry } })).Expect(BadRequest);

        // Hidden templates and packages disappear too.
        (await HideFrom(gm, $"/api/default-characters/{tpl}/visibility", bob.UserId)).Expect(OK);
        (await bob.Get($"/api/default-characters/{tpl}")).Expect(NotFound);
        Assert.Empty((await bob.Get($"/api/packages/{core}/default-characters")).Expect(OK).Array);
        (await gm.Put($"/api/packages/{core}/visibility", new { mode = "AllPlayers" })).Expect(OK);
        (await bob.Get($"/api/packages/{core}")).Expect(NotFound);
        Assert.Empty((await bob.Get($"/api/groups/{group}/packages")).Expect(OK).Array);
        (await gm.Get($"/api/packages/{core}")).Expect(OK);
    }

    [Fact]
    public async Task Modify_own_packages_decides_whether_a_player_owner_has_full_control()
    {
        var gm = await NewUser();
        var player = await NewUser();
        var group = await NewGroup(gm);
        await Join(gm, player, group);
        (await AllowAll(gm, group, "AddPackages")).Expect(OK);
        var brew = await NewPackage(player, group, "Brew");
        var gmAbility = await NewAbility(gm, brew, "Gm Thing");
        (await HideFrom(gm, $"/api/abilities/{gmAbility}/visibility", player.UserId)).Expect(OK);

        // Allowed by default: the owner sees and changes everything in it.
        (await player.Patch($"/api/abilities/{gmAbility}", new { description = "Mine" })).Expect(OK);
        Assert.Equal(1, (await player.Get($"/api/packages/{brew}")).Expect(OK).Body.I("abilityCount"));

        // Restricted: treated as someone else's package.
        (await gm.Put($"/api/groups/{group}/rules/ModifyOwnPackages", new { mode = "AllPlayers" })).Expect(OK);
        (await player.Get($"/api/abilities/{gmAbility}")).Expect(NotFound);
        (await player.Post("/api/abilities", new { name = "New", packageId = brew })).Expect(Forbidden);
        (await player.Delete($"/api/packages/{brew}")).Expect(Forbidden);
        (await gm.Put($"/api/packages/{brew}/visibility", new { mode = "AllPlayers" })).Expect(OK);
        (await player.Get($"/api/packages/{brew}")).Expect(NotFound);

        // Back on: the owner can delete it, as can any GM.
        (await gm.Put($"/api/groups/{group}/rules/ModifyOwnPackages", new { mode = "Nobody" })).Expect(OK);
        (await player.Get($"/api/packages/{brew}")).Expect(OK);
        (await player.Delete($"/api/packages/{brew}")).Expect(NoContent);
    }

    [Fact]
    public async Task A_gms_package_is_deleted_only_by_that_gm_while_they_are_in_the_group()
    {
        var owner = await NewUser();
        var gm = await NewUser();
        var group = await NewGroup(owner);
        await Join(owner, gm, group);
        (await owner.Put($"/api/groups/{group}/members/{gm.UserId}/role", new { role = "Gm" })).Expect(OK);
        var gmPackage = await NewPackage(gm, group, "Gm's");

        Assert.Equal("NotAllowed", (await owner.Delete($"/api/packages/{gmPackage}")).Expect(Forbidden).Code);
        (await gm.Delete($"/api/groups/{group}/members/me")).Expect(NoContent);
        (await owner.Delete($"/api/packages/{gmPackage}")).Expect(NoContent);

        // A player's package goes with its owner's account, to the group's owner.
        var player = await NewUser();
        await Join(owner, player, group);
        (await AllowAll(owner, group, "AddPackages")).Expect(OK);
        var brew = await NewPackage(player, group, "Brew");
        var ability = await NewAbility(player, brew, "Thing");
        (await player.Delete("/api/users/me", new { password = ApiClient.Password })).Expect(NoContent);
        var after = (await owner.Get($"/api/packages/{brew}")).Expect(OK);
        Assert.Equal(owner.Username, after["owner"].S("username"));
        (await owner.Get($"/api/abilities/{ability}")).Expect(OK);
    }

    [Fact]
    public async Task Group_content_stays_in_its_group_for_now()
    {
        var gm = await NewUser();
        var group = await NewGroup(gm);
        var core = await NewPackage(gm, group);
        var other = await NewPackage(gm, group, "Other");
        var fireball = await NewAbility(gm, core, "Fireball");
        var tpl = (await gm.Post($"/api/packages/{core}/default-characters", new { name = "Wizard" })).Expect(Created).Id;
        var personal = (await gm.Post("/api/packages", new { name = "Mine" })).Expect(Created).Id;
        var library = (await gm.Post("/api/abilities", new { name = "Lib" })).Expect(Created).Id;

        // Moves and copies within the group work; across the boundary they don't.
        (await gm.Post($"/api/abilities/{fireball}/copy", new { packageId = other })).Expect(Created);
        (await gm.Post($"/api/abilities/{fireball}/copy", new { packageId = personal })).Expect(BadRequest);
        (await gm.Post($"/api/abilities/{fireball}/move", new { packageId = (string?)null })).Expect(BadRequest);
        (await gm.Post($"/api/abilities/{library}/move", new { packageId = core })).Expect(BadRequest);
        (await gm.Post($"/api/abilities/{fireball}/move", new { packageId = other })).Expect(Conflict); // the copy is there
        (await gm.Post($"/api/abilities/{fireball}/move?replaceExisting=true", new { packageId = other })).Expect(OK);

        // Not on characters outside the group, and not published.
        (await gm.Post("/api/characters", new { name = "Hero", defaultCharacterId = tpl })).Expect(BadRequest);
        var hero = (await gm.Post("/api/characters", new { name = "Hero" })).Expect(Created).Id;
        (await gm.Post($"/api/characters/{hero}/abilities", new { sourceAbilityId = fireball })).Expect(BadRequest);
        (await gm.Post("/api/postings", new { kind = "Ability", sourceId = fireball })).Expect(BadRequest);
        (await gm.Post("/api/postings", new { kind = "Package", sourceId = core })).Expect(BadRequest);
    }

    [Fact]
    public async Task A_package_that_characters_use_can_be_deleted()
    {
        var api = await NewUser();
        var pkg = (await api.Post("/api/packages", new { name = "System" })).Expect(Created).Id;
        var ability = await NewAbility(api, pkg, "Strength");
        await api.AddAttribute(ability, "Score", "Number", "10");
        var tpl = (await api.Post($"/api/packages/{pkg}/default-characters", new { name = "Fighter" })).Expect(Created).Id;
        (await api.Post($"/api/default-characters/{tpl}/abilities", new { abilityId = ability })).Expect(Created);
        var hero = (await api.Post("/api/characters", new { name = "Hero", defaultCharacterId = tpl })).Expect(Created).Id;

        (await api.Delete($"/api/packages/{pkg}")).Expect(NoContent);
        var sheet = (await api.Get($"/api/characters/{hero}")).Expect(OK);
        Assert.True(sheet.Body.IsNull("packageId"));
        Assert.True(sheet.Body.IsNull("defaultCharacterId"));
        var strength = sheet.Body.FindAbility("Strength");
        Assert.NotNull(strength);
        Assert.True(strength.IsNull("sourceId"));
    }
}
