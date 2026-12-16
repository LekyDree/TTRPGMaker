using TTRPGMaker.Api.Tests.Infrastructure;
using Xunit;
using static System.Net.HttpStatusCode;

namespace TTRPGMaker.Api.Tests;

public class CommunityTests : ApiTest
{
    public CommunityTests(ApiFactory factory) : base(factory)
    {
    }

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    /// <summary>A library ability with a Score (16) and a Modifier formula.</summary>
    private static async Task<ApiResponse> Ability(ApiClient api, string name, string? packageId = null)
    {
        var ability = (await api.Post("/api/abilities", new { name, description = "desc", packageId })).Expect(Created);
        await api.AddAttribute(ability.Id, "Score", "Number", "16");
        await api.AddAttribute(ability.Id, "Modifier", "Number", formula: "floor((this.[Score] - 10) / 2)");
        return ability;
    }

    /// <summary>Saves and publishes in one step (?publish=true). query adds more parameters, e.g. "?acknowledgeWarnings=true".</summary>
    private static Task<ApiResponse> Publish(ApiClient api, string kind, string sourceId, object? extra = null, string query = "") =>
        SaveDraft(api, kind, sourceId, extra, "?publish=true" + (query.Length == 0 ? "" : "&" + query.TrimStart('?')));

    private static async Task<ApiResponse> SaveDraft(ApiClient api, string kind, string sourceId, object? extra = null, string query = "")
    {
        var body = new Dictionary<string, object?> { ["kind"] = kind, ["sourceId"] = sourceId };
        if (extra is not null)
        {
            foreach (var p in extra.GetType().GetProperties())
            {
                body[char.ToLowerInvariant(p.Name[0]) + p.Name[1..]] = p.GetValue(extra);
            }
        }

        return await api.Post("/api/postings" + query, body);
    }

    private static Task<ApiResponse> Download(ApiClient api, string postingId, object? body = null, string query = "") =>
        api.Post($"/api/postings/{postingId}/download{query}", body ?? new { });

    [Fact]
    public async Task Publishing_snapshots_the_ability_and_versions_keep_old_content()
    {
        var api = await NewUser();
        var name = Unique("Blast");
        var ability = await Ability(api, name);
        var tag = (await api.Post("/api/tags", new { name = Unique("Fire") })).Expect(OK);
        (await api.Post($"/api/abilities/{ability.Id}/tags/{tag.Id}")).Expect(NoContent);

        var posting = (await Publish(api, "Ability", ability.Id, new { description = "Listing text", releaseNotes = "First" })).Expect(Created);
        Assert.Equal("Active", posting.S("status"));
        Assert.Equal(name, posting.S("name"));
        Assert.Equal("Listing text", posting.S("description"));
        Assert.Equal(1, posting["latestVersion"].I("versionNumber"));
        Assert.Equal(new[] { tag.S("name") }, posting.Body.A("tags").Select(t => t!.GetValue<string>()));

        // Editing the ability later doesn't touch the posting.
        (await api.Patch($"/api/abilities/{ability.Id}", new { description = "changed" })).Expect(OK);
        var v1 = (await api.Get($"/api/postings/{posting.Id}/versions/1")).Expect(OK);
        Assert.Equal("desc", v1["content"].S("description"));
        Assert.Equal(2, v1["content"].A("attributes").Count);

        // A new version from the edited ability.
        var updated = (await api.Post($"/api/postings/{posting.Id}/versions?publish=true", new { sourceId = ability.Id, releaseNotes = "Second" })).Expect(OK);
        Assert.Equal(2, updated["latestVersion"].I("versionNumber"));
        var versions = (await api.Get($"/api/postings/{posting.Id}/versions")).Expect(OK);
        Assert.Equal(new[] { 2, 1 }, versions.Array.Select(v => v.I("versionNumber")));
        Assert.Equal("changed", (await api.Get($"/api/postings/{posting.Id}/versions/2")).Expect(OK)["content"].S("description"));

        // Anyone, signed in or not, can browse and read it; tags filter.
        var anon = Factory.NewClient();
        var page = (await anon.Get($"/api/postings?kind=Ability&search={Uri.EscapeDataString(name)}&tags={Uri.EscapeDataString(tag.S("name")!)}")).Expect(OK);
        Assert.Equal(1, page.Body.I("totalCount"));
        Assert.Equal(posting.Id, page.Body.A("items")[0].S("id"));
        Assert.True(page.Body.A("items")[0].IsNull("likedByMe"));
        (await anon.Get($"/api/postings/{posting.Id}")).Expect(OK);
        (await anon.Get("/api/postings")).Expect(BadRequest); // kind is required

        // Download an old version.
        var other = await NewUser();
        var copy = (await Download(other, posting.Id, new { version = 1 })).Expect(Created);
        Assert.Equal(1, copy.Body.I("version"));
        var downloaded = (await other.Get($"/api/abilities/{copy.Id}")).Expect(OK);
        Assert.Equal("desc", downloaded.S("description"));
        Assert.Equal(new[] { tag.S("name") }, downloaded.Body.A("tags").Select(t => t!.GetValue<string>()));
    }

    [Fact]
    public async Task Formula_errors_block_publishing_and_outside_references_need_acknowledging()
    {
        var api = await NewUser();
        var broken = (await api.Post("/api/abilities", new { name = Unique("Broken"), description = (string?)null })).Expect(Created);
        await api.AddAttribute(broken.Id, "Bad", "Number", formula: "this.[Missing] + 1");
        var error = (await Publish(api, "Ability", broken.Id)).Expect(BadRequest);
        Assert.Equal("FormulaErrors", error.Code);
        Assert.Equal("Bad", error.Body.A("formulaErrors")[0].S("attributeName"));
        (await Publish(api, "Ability", broken.Id, query: "?acknowledgeWarnings=true")).Expect(BadRequest);

        var outside = (await api.Post("/api/abilities", new { name = Unique("Attack"), description = (string?)null })).Expect(Created);
        await api.AddAttribute(outside.Id, "Bonus", "Number", formula: "[Strength].[Modifier] + 2");
        await api.AddAttribute(outside.Id, "Double", "Number", formula: "this.[Bonus] * 2"); // depends on the outside reference
        var warning = (await Publish(api, "Ability", outside.Id)).Expect(Conflict);
        Assert.Equal("ExternalReferences", warning.Code);
        Assert.Equal("[Strength].[Modifier]", warning.Body.A("externalReferences")[0].A("references")[0]!.GetValue<string>());
        (await Publish(api, "Ability", outside.Id, query: "?acknowledgeWarnings=true")).Expect(Created);
    }

    [Fact]
    public async Task Likes_and_downloads_count_once_per_user()
    {
        var api = await NewUser();
        var posting = (await Publish(api, "Ability", (await Ability(api, Unique("Count"))).Id)).Expect(Created);
        var path = $"/api/postings/{posting.Id}";

        // Your own posting can be liked; liking twice is still one like.
        Assert.Equal(1, (await api.Put($"{path}/like", null)).Expect(OK).Body.I("likeCount"));
        Assert.Equal(1, (await api.Put($"{path}/like", null)).Expect(OK).Body.I("likeCount"));
        var fan = await NewUser();
        Assert.Equal(2, (await fan.Put($"{path}/like", null)).Expect(OK).Body.I("likeCount"));
        Assert.True((await fan.Get(path)).Expect(OK).Body!["likedByMe"]!.GetValue<bool>());
        Assert.Equal(1, (await fan.Delete($"{path}/like")).Expect(OK).Body.I("likeCount"));
        Assert.Equal(1, (await fan.Delete($"{path}/like")).Expect(OK).Body.I("likeCount"));

        (await Download(fan, posting.Id)).Expect(Created);
        (await Download(fan, posting.Id)).Expect(Created);
        (await Download(api, posting.Id)).Expect(Created);
        var after = (await api.Get(path)).Expect(OK);
        Assert.Equal(2, after.Body.I("downloadCount"));
        Assert.Equal(1, after.Body.I("likeCount"));

        // A deleted account's like stops counting, but its download still counts.
        (await api.Put($"{path}/like", null)).Expect(OK);
        (await fan.Put($"{path}/like", null)).Expect(OK);
        (await fan.Delete("/api/users/me", new { password = ApiClient.Password })).Expect(NoContent);
        var final = (await api.Get(path)).Expect(OK);
        Assert.Equal(1, final.Body.I("likeCount"));
        Assert.Equal(2, final.Body.I("downloadCount"));
    }

    [Fact]
    public async Task Ability_downloads_into_a_package_handle_name_clashes()
    {
        var publisher = await NewUser();
        var name = Unique("Clash");
        var posting = (await Publish(publisher, "Ability", (await Ability(publisher, name)).Id)).Expect(Created);

        var me = await NewUser();
        var pkg = (await me.Post("/api/packages", new { name = "Mine", description = (string?)null })).Expect(Created);
        var mine = (await me.Post("/api/abilities", new { name, description = "my own", packageId = pkg.Id })).Expect(Created);

        var conflict = (await Download(me, posting.Id, new { packageId = pkg.Id })).Expect(Conflict);
        Assert.Equal("NameConflict", conflict.Code);
        Assert.Equal(mine.Id, conflict.S("conflictingAbilityId"));

        (await Download(me, posting.Id, new { packageId = pkg.Id }, "?onNameConflict=Rename")).Expect(BadRequest); // needs ?name=
        var renamed = (await Download(me, posting.Id, new { packageId = pkg.Id }, "?onNameConflict=Rename&name=Renamed")).Expect(Created);
        Assert.Equal("Renamed", renamed.S("name"));
        Assert.Equal(pkg.Id, renamed.S("packageId"));

        var replaced = (await Download(me, posting.Id, new { packageId = pkg.Id }, "?onNameConflict=Replace")).Expect(Created);
        (await me.Get($"/api/abilities/{mine.Id}")).Expect(NotFound);
        Assert.Equal("desc", (await me.Get($"/api/abilities/{replaced.Id}")).Expect(OK).S("description"));

        // Copies keep the origin, so publishing the copy credits the original publisher.
        var copy = (await me.Post($"/api/abilities/{replaced.Id}/copy", new { packageId = (string?)null })).Expect(Created);
        var mineOnline = (await Publish(me, "Ability", copy.Id)).Expect(Created);
        var credits = (await me.Get($"/api/postings/{mineOnline.Id}/credits")).Expect(OK);
        Assert.Equal(new[] { me.Username, publisher.Username }, credits.Body.A("users").Select(u => u.S("username")));
        var lineage = (await me.Get($"/api/postings/{mineOnline.Id}/lineage")).Expect(OK);
        Assert.Equal(posting.Id, lineage.Body.A("parents")[0].S("id"));
    }

    [Fact]
    public async Task Package_downloads_bring_abilities_tags_and_default_characters()
    {
        var publisher = await NewUser();
        var pkgName = Unique("System");
        var pkg = (await publisher.Post("/api/packages", new { name = pkgName, description = "A system" })).Expect(Created);
        var strength = await Ability(publisher, "Strength", pkg.Id);
        var tag = (await publisher.Post("/api/tags", new { name = "stat" })).Expect(OK);
        (await publisher.Post($"/api/abilities/{strength.Id}/tags/{tag.Id}")).Expect(NoContent);
        var tpl = (await publisher.Post($"/api/packages/{pkg.Id}/default-characters", new { name = "Fighter", description = (string?)null })).Expect(Created);
        var stats = (await publisher.Post($"/api/default-characters/{tpl.Id}/categories", new { name = "Stats" })).Expect(Created);
        (await publisher.Post($"/api/default-characters/{tpl.Id}/abilities", new { abilityId = strength.Id, categoryId = stats.Id })).Expect(Created);
        var posting = (await Publish(publisher, "Package", pkg.Id)).Expect(Created);

        var me = await NewUser();
        var download = (await Download(me, posting.Id)).Expect(Created);
        var abilities = (await me.Get($"/api/abilities?packageIds={download.Id}")).Expect(OK);
        Assert.Equal(new[] { "Strength" }, abilities.Names);
        Assert.Equal("stat", abilities[0].A("tags")[0]!.GetValue<string>());
        var templates = (await me.Get($"/api/packages/{download.Id}/default-characters")).Expect(OK);
        var template = (await me.Get($"/api/default-characters/{templates[0].S("id")}")).Expect(OK);
        Assert.Equal("Stats", template.Body.A("categories")[0].S("name"));
        Assert.Equal("Strength", template.Body.A("categories")[0].A("abilities")[0].S("abilityName"));

        // Same name again: cancel, rename or replace.
        var conflict = (await Download(me, posting.Id)).Expect(Conflict);
        Assert.Equal("NameConflict", conflict.Code);
        Assert.Equal(download.Id, conflict.S("conflictingPackageId"));
        (await Download(me, posting.Id, query: "?onNameConflict=Rename&name=Second Copy")).Expect(Created);

        // Replacing a package that a character was made from is allowed: the character keeps its abilities, unlinked.
        var hero = (await me.Post("/api/characters", new { name = "Hero", defaultCharacterId = templates[0].S("id") })).Expect(Created);
        var replaced = (await Download(me, posting.Id, query: "?onNameConflict=Replace")).Expect(Created);
        Assert.NotEqual(download.Id, replaced.Id);
        (await me.Get($"/api/packages/{download.Id}")).Expect(NotFound);
        var heroSheet = (await me.Get($"/api/characters/{hero.Id}")).Expect(OK);
        Assert.True(heroSheet.Body.IsNull("packageId"));
    }

    [Fact]
    public async Task Character_downloads_follow_the_package_requirement()
    {
        var publisher = await NewUser();
        var pkg = (await publisher.Post("/api/packages", new { name = Unique("Base"), description = (string?)null })).Expect(Created);
        var strength = await Ability(publisher, "Strength", pkg.Id);
        var tpl = (await publisher.Post($"/api/packages/{pkg.Id}/default-characters", new { name = "T", description = (string?)null })).Expect(Created);
        (await publisher.Post($"/api/default-characters/{tpl.Id}/abilities", new { abilityId = strength.Id })).Expect(Created);
        var hero = (await publisher.Post("/api/characters", new { name = "Hero", defaultCharacterId = tpl.Id })).Expect(Created);
        var score = hero.Body.FindAbility("Strength").AttributesByName()["Score"];
        (await publisher.Put($"/api/attribute-instances/{score.S("id")}/value", new { value = "18" })).Expect(OK);

        var packagePosting = (await Publish(publisher, "Package", pkg.Id)).Expect(Created);
        (await Publish(publisher, "Ability", strength.Id, new { requiredPackage = new { postingId = packagePosting.Id, requirement = "Require" } })).Expect(BadRequest);
        var required = (await Publish(publisher, "Character", hero.Id, new { requiredPackage = new { postingId = packagePosting.Id, requirement = "Require" } })).Expect(Created);
        Assert.Equal("Require", required["latestVersion"]["requiredPackage"].S("requirement"));

        var me = await NewUser();
        var conflict = (await Download(me, required.Id)).Expect(Conflict);
        Assert.Equal("PackageRequired", conflict.Code);
        Assert.Equal(packagePosting.Id, conflict.S("postingId"));
        (await Download(me, required.Id, query: "?requiredPackage=Skip")).Expect(BadRequest);

        // Download the package alongside: the character links to it and keeps its values.
        var download = (await Download(me, required.Id, query: "?requiredPackage=Download")).Expect(Created);
        var linkedPackage = download.S("packageId")!;
        var sheet = (await me.Get($"/api/characters/{download.Id}")).Expect(OK);
        Assert.Equal(linkedPackage, sheet.S("packageId"));
        var attributes = sheet.Body.FindAbility("Strength").AttributesByName();
        Assert.Equal("18", attributes["Score"].S("value"));
        Assert.Equal("4", attributes["Modifier"].S("value"));
        Assert.Equal(1, (await me.Get($"/api/postings/{packagePosting.Id}")).Expect(OK).Body.I("downloadCount"));

        // Again: the package name is now taken, so pick yours (or rename it).
        Assert.Equal("RequiredPackageNameConflict", (await Download(me, required.Id, query: "?requiredPackage=Download")).Expect(Conflict).Code);
        var second = (await Download(me, required.Id, query: $"?requiredPackageId={linkedPackage}")).Expect(Created);
        Assert.Equal(linkedPackage, second.S("packageId"));

        // Only recommended: going without is allowed.
        var warned = (await Publish(publisher, "Character", hero.Id, new { requiredPackage = new { postingId = packagePosting.Id, requirement = "Warn" } })).Expect(Created);
        Assert.Equal("PackageRecommended", (await Download(me, warned.Id)).Expect(Conflict).Code);
        var skipped = (await Download(me, warned.Id, query: "?requiredPackage=Skip")).Expect(Created);
        Assert.True(skipped.Body.IsNull("packageId"));
    }

    [Fact]
    public async Task Collaborators_must_accept_before_publishing_and_are_credited()
    {
        var publisher = await NewUser();
        var helper = await NewUser();
        var stranger = await NewUser();
        var ability = await Ability(publisher, Unique("Team"));

        (await Publish(publisher, "Ability", ability.Id, new { collaborators = new[] { publisher.Username } })).Expect(BadRequest);
        (await Publish(publisher, "Ability", ability.Id, new { collaborators = new[] { "no-such-user-" + NewId() } })).Expect(BadRequest);

        // Uploading straight away is refused while collaborators haven't accepted, and saves nothing.
        var refused = (await Publish(publisher, "Ability", ability.Id, new { collaborators = new[] { helper.Username } })).Expect(Conflict);
        Assert.Equal("CollaboratorsPending", refused.Code);
        Assert.Empty((await helper.Get("/api/notifications")).Expect(OK).Array);

        var draft = (await SaveDraft(publisher, "Ability", ability.Id, new { collaborators = new[] { helper.Username } })).Expect(Created);
        Assert.Equal("Draft", draft.S("status"));
        Assert.Equal("Pending", draft.Body.A("collaborators")[0].S("status"));
        (await stranger.Get($"/api/postings/{draft.Id}")).Expect(NotFound);
        (await Factory.NewClient().Get($"/api/postings/{draft.Id}")).Expect(NotFound);

        // The helper is notified and can see the draft's content.
        var invite = (await helper.Get("/api/notifications?unreadOnly=true")).Expect(OK);
        Assert.Equal("CollaborationInvite", invite[0].S("type"));
        Assert.Equal(publisher.Username, invite[0]["actor"].S("username"));
        (await helper.Get($"/api/postings/{draft.Id}/versions/1")).Expect(OK);
        Assert.Equal(ability.S("name"), (await helper.Get($"/api/postings/{draft.Id}/draft")).Expect(OK)["content"].S("name"));
        (await helper.Put($"/api/postings/{draft.Id}/draft", new { sourceId = ability.Id, releaseNotes = (string?)null, requiredPackage = (object?)null }))
            .Expect(NotFound); // only the publisher edits
        Assert.Equal("Pending", (await helper.Get("/api/users/me/collaborations")).Expect(OK)[0].S("status"));

        var blocked = (await publisher.Post($"/api/postings/{draft.Id}/publish")).Expect(Conflict);
        Assert.Equal("CollaboratorsPending", blocked.Code);

        (await helper.Post($"/api/postings/{draft.Id}/collaborators/me/accept")).Expect(OK);
        Assert.Equal("CollaborationAccepted", (await publisher.Get("/api/notifications")).Expect(OK)[0].S("type"));
        var live = (await publisher.Post($"/api/postings/{draft.Id}/publish")).Expect(OK);
        Assert.Equal("Active", live.S("status"));

        var credits = (await stranger.Get($"/api/postings/{draft.Id}/credits")).Expect(OK);
        Assert.Equal(new[] { publisher.Username, helper.Username }, credits.Body.A("users").Select(u => u.S("username")));
        Assert.Equal("Collaborator", credits.Body.A("users")[1].A("credits")[0].S("role"));

        // A new version with a new collaborator waits for them only.
        var latecomer = await NewUser();
        var pending = (await publisher.Post($"/api/postings/{draft.Id}/versions",
            new { sourceId = ability.Id, collaborators = new[] { helper.Username, latecomer.Username } })).Expect(OK);
        Assert.Equal(1, pending["latestVersion"].I("versionNumber"));
        Assert.Equal(2, pending["pendingVersion"].I("versionNumber"));
        Assert.True((await stranger.Get($"/api/postings/{draft.Id}")).Expect(OK).Body.IsNull("pendingVersion"));
        (await latecomer.Post($"/api/postings/{draft.Id}/collaborators/me/decline")).Expect(OK);
        (await publisher.Post($"/api/postings/{draft.Id}/publish")).Expect(Conflict);
        (await publisher.Delete($"/api/postings/{draft.Id}/collaborators/{helper.UserId}")).Expect(Conflict); // accepted: only they can leave
        (await publisher.Delete($"/api/postings/{draft.Id}/collaborators/{latecomer.UserId}")).Expect(NoContent);
        Assert.Equal(2, (await publisher.Post($"/api/postings/{draft.Id}/publish")).Expect(OK)["latestVersion"].I("versionNumber"));

        // A collaborator can leave, which removes their credit.
        (await helper.Delete($"/api/postings/{draft.Id}/collaborators/{helper.UserId}")).Expect(NoContent);
        var after = (await stranger.Get($"/api/postings/{draft.Id}/credits")).Expect(OK);
        Assert.Equal(new[] { publisher.Username }, after.Body.A("users").Select(u => u.S("username")));
        Assert.Equal("CollaboratorLeft", (await publisher.Get("/api/notifications")).Expect(OK)[0].S("type"));
    }

    [Fact]
    public async Task Lineage_and_credits_survive_deleted_postings_and_accounts()
    {
        var original = await NewUser();
        var first = (await Publish(original, "Ability", (await Ability(original, Unique("Root"))).Id)).Expect(Created);

        var middle = await NewUser();
        var pkg = (await middle.Post("/api/packages", new { name = Unique("Mid"), description = (string?)null })).Expect(Created);
        (await Download(middle, first.Id, new { packageId = pkg.Id })).Expect(Created);
        var second = (await Publish(middle, "Package", pkg.Id)).Expect(Created);

        var last = await NewUser();
        var downloaded = (await Download(last, second.Id)).Expect(Created);
        var abilityId = (await last.Get($"/api/abilities?packageIds={downloaded.Id}")).Expect(OK)[0].S("id")!;
        var third = (await Publish(last, "Ability", abilityId)).Expect(Created);

        var credits = (await last.Get($"/api/postings/{third.Id}/credits")).Expect(OK);
        // This posting's publisher first, then everyone upstream (alphabetical).
        var names = credits.Body.A("users").Select(u => u.S("username")).ToList();
        Assert.Equal(last.Username, names[0]);
        Assert.Equal(new[] { middle.Username, original.Username }.OrderBy(n => n, StringComparer.Ordinal), names.Skip(1));

        // The first posting is deleted and its publisher's account too.
        (await original.Delete($"/api/postings/{first.Id}")).Expect(NoContent);
        var tombstone = (await last.Get($"/api/postings/{first.Id}")).Expect(OK);
        Assert.Equal("Deleted", tombstone.S("status"));
        Assert.True((await last.Get($"/api/postings/{first.Id}/versions/1")).Expect(OK).Body.IsNull("content"));
        (await Download(last, first.Id)).Expect(NotFound);
        (await last.Put($"/api/postings/{first.Id}/like", null)).Expect(NotFound);
        (await original.Delete("/api/users/me", new { password = ApiClient.Password })).Expect(NoContent);

        var after = (await last.Get($"/api/postings/{third.Id}/credits")).Expect(OK);
        Assert.Equal(new[] { last.Username, middle.Username }, after.Body.A("users").Select(u => u.S("username")));
        Assert.Equal(1, after.Body.I("deletedUserCount"));

        var lineage = (await last.Get($"/api/postings/{second.Id}/lineage")).Expect(OK);
        Assert.Equal("Deleted", lineage.Body.A("parents")[0].S("status"));
        Assert.True(lineage.Body.A("parents")[0].IsNull("publisher"));
        Assert.Equal(third.Id, lineage.Body.A("children")[0].S("id"));
    }

    [Fact]
    public async Task Browse_sorts_pages_and_profiles_list_postings()
    {
        var api = await NewUser();
        var token = Guid.NewGuid().ToString("N")[..8];
        var ids = new List<string>();
        foreach (var letter in new[] { "C", "A", "B" })
        {
            ids.Add((await Publish(api, "Ability", (await Ability(api, $"{letter} {token}")).Id)).Expect(Created).Id);
        }

        (await api.Put($"/api/postings/{ids[2]}/like", null)).Expect(OK); // B is liked

        async Task<List<string?>> Names(string query) =>
            (await api.Get($"/api/postings?kind=Ability&search={token}{query}")).Expect(OK).Body.A("items").Select(i => i.S("name")?[..1]).ToList();

        Assert.Equal(new[] { "A", "B", "C" }, await Names("&sort=Alphabetical"));
        Assert.Equal(new[] { "C", "B", "A" }, await Names("&sort=Alphabetical&direction=Desc"));
        Assert.Equal("B", (await Names(""))[0]); // likes by default
        Assert.Equal("B", (await Names("&sort=Trending"))[0]);
        Assert.Equal(new[] { "C", "A", "B" }, await Names("&sort=Published&direction=Asc"));
        var page2 = (await api.Get($"/api/postings?kind=Ability&search={token}&sort=Alphabetical&page=2&pageSize=2")).Expect(OK);
        Assert.Equal(3, page2.Body.I("totalCount"));
        Assert.Equal(new[] { "C" }, page2.Body.A("items").Select(i => i.S("name")?[..1]));
        Assert.Empty((await api.Get($"/api/postings?kind=Package&search={token}")).Expect(OK).Body.A("items"));
        (await api.Get("/api/postings?kind=Ability&pageSize=500")).Expect(BadRequest);

        var anon = Factory.NewClient();
        var profile = (await anon.Get($"/api/profiles/{api.Username}")).Expect(OK);
        Assert.Equal(3, profile.Body.I("abilityPostings"));
        Assert.Equal(3, (await anon.Get($"/api/profiles/{api.Username}/postings")).Expect(OK).Body.I("totalCount"));
        (await anon.Get($"/api/profiles/nobody-{token}")).Expect(NotFound);

        // Deleted postings leave browse and the profile, but stay in your own list.
        (await api.Delete($"/api/postings/{ids[0]}")).Expect(NoContent);
        Assert.Equal(new[] { "A", "B" }, await Names("&sort=Alphabetical"));
        Assert.Equal(2, (await anon.Get($"/api/profiles/{api.Username}/postings")).Expect(OK).Body.I("totalCount"));
        Assert.Equal(1, (await api.Get("/api/users/me/postings?status=Deleted")).Expect(OK).Body.I("totalCount"));
    }

    [Fact]
    public async Task Listing_description_tags_and_drafts_are_managed_by_the_publisher()
    {
        var api = await NewUser();
        var other = await NewUser();
        var posting = (await Publish(api, "Ability", (await Ability(api, Unique("Edit"))).Id)).Expect(Created);
        var path = $"/api/postings/{posting.Id}";

        Assert.Equal("New text", (await api.Patch(path, new { description = "New text" })).Expect(OK).S("description"));
        Assert.True((await api.Patch(path, new { description = (string?)null })).Expect(OK).Body.IsNull("description"));
        (await api.Patch(path, new { name = "x" })).Expect(BadRequest);
        (await other.Patch(path, new { description = "hijack" })).Expect(NotFound);

        var fire = (await api.Post("/api/tags", new { name = "Fire Magic" })).Expect(OK);
        var ice = (await api.Post("/api/tags", new { name = "Ice" })).Expect(OK);
        (await api.Post($"{path}/tags/{fire.Id}")).Expect(NoContent);
        (await api.Post($"{path}/tags/{fire.Id}")).Expect(NoContent); // already there: no-op
        (await api.Post($"{path}/tags/{ice.Id}")).Expect(NoContent);
        (await api.Delete($"{path}/tags/{ice.Id}")).Expect(NoContent);
        (await api.Delete($"{path}/tags/{ice.Id}")).Expect(NoContent); // already gone: no-op
        (await api.Post($"{path}/tags/{Guid.NewGuid()}")).Expect(NotFound);
        (await other.Post($"{path}/tags/{ice.Id}")).Expect(NotFound);
        Assert.Equal(new[] { "fire magic" }, (await api.Get(path)).Expect(OK).Body.A("tags").Select(t => t!.GetValue<string>()));
        var copy = (await Download(other, posting.Id)).Expect(Created);
        Assert.Equal(new[] { "fire magic" }, (await other.Get($"/api/abilities/{copy.Id}")).Expect(OK).Body.A("tags").Select(t => t!.GetValue<string>()));

        var pkg = (await api.Post("/api/packages", new { name = Unique("NoTags"), description = (string?)null })).Expect(Created);
        var pkgPosting = (await Publish(api, "Package", pkg.Id)).Expect(Created);
        (await api.Post($"/api/postings/{pkgPosting.Id}/tags/{fire.Id}")).Expect(BadRequest);

        // A draft with a collaborator can be discarded entirely.
        var draft = (await SaveDraft(api, "Ability", (await Ability(api, Unique("Gone"))).Id, new { collaborators = new[] { other.Username } })).Expect(Created);
        (await api.Delete($"/api/postings/{draft.Id}/draft")).Expect(NoContent);
        (await api.Get($"/api/postings/{draft.Id}")).Expect(NotFound);
        Assert.Empty((await other.Get("/api/notifications")).Expect(OK).Array.Where(n => n.S("postingId") == draft.Id));
    }

    [Fact]
    public async Task Drafts_are_saved_edited_and_then_published()
    {
        var api = await NewUser();
        var other = await NewUser();
        var ability = await Ability(api, Unique("Draft"));

        var draft = (await SaveDraft(api, "Ability", ability.Id, new { releaseNotes = "First" })).Expect(Created);
        var path = $"/api/postings/{draft.Id}";
        Assert.Equal("Draft", draft.S("status"));
        Assert.True(draft.Body.IsNull("latestVersion"));
        Assert.Equal(1, draft["pendingVersion"].I("versionNumber"));
        Assert.Equal(ability.Id, draft["pendingVersion"].S("sourceId"));
        Assert.Empty(draft["pendingVersion"].A("formulaErrors"));
        (await other.Get(path)).Expect(NotFound);
        (await other.Get($"{path}/draft")).Expect(NotFound);
        Assert.Empty((await other.Get($"/api/postings?kind=Ability&search={Uri.EscapeDataString(ability.S("name")!)}")).Expect(OK).Body.A("items"));

        // Saving keeps going with formula errors; the draft shows them and publishing is blocked.
        await api.AddAttribute(ability.Id, "Bad", "Number", formula: "this.[Missing] + 1");
        var edited = (await api.Put($"{path}/draft", new { sourceId = ability.Id, releaseNotes = "Notes", requiredPackage = (object?)null })).Expect(OK);
        Assert.Equal("Notes", edited["pendingVersion"].S("releaseNotes"));
        Assert.Equal("Bad", edited["pendingVersion"].A("formulaErrors")[0].S("attributeName"));
        (await api.Put($"{path}/draft", new { sourceId = ability.Id })).Expect(BadRequest); // PUT is a full replace
        Assert.Equal("FormulaErrors", (await api.Post($"{path}/publish")).Expect(BadRequest).Code);

        // PATCH sourceId re-snapshots (the name follows); other fields leave the content alone.
        var cleanName = Unique("Clean");
        var clean = await Ability(api, cleanName);
        var patched = (await api.Patch($"{path}/draft", new { sourceId = clean.Id })).Expect(OK);
        Assert.Equal(cleanName, patched.S("name"));
        Assert.Empty(patched["pendingVersion"].A("formulaErrors"));
        Assert.Equal("Notes", patched["pendingVersion"].S("releaseNotes"));
        (await api.Patch($"/api/abilities/{clean.Id}", new { description = "changed later" })).Expect(OK);
        Assert.Equal("Edited", (await api.Patch($"{path}/draft", new { releaseNotes = "Edited" })).Expect(OK)["pendingVersion"].S("releaseNotes"));
        Assert.Equal("desc", (await api.Get($"{path}/draft")).Expect(OK)["content"].S("description")); // not re-snapshotted
        (await api.Patch($"{path}/draft", new { name = "x" })).Expect(BadRequest);
        (await api.Patch($"{path}/draft", new { requiredPackage = new { postingId = draft.Id, requirement = "Warn" } })).Expect(BadRequest); // abilities can't
        (await other.Patch($"{path}/draft", new { releaseNotes = "hijack" })).Expect(NotFound);

        var live = (await api.Post($"{path}/publish")).Expect(OK);
        Assert.Equal("Active", live.S("status"));
        Assert.Equal(cleanName, live.S("name"));
        Assert.Equal("Edited", live["latestVersion"].S("releaseNotes"));
        Assert.True(live["latestVersion"].IsNull("sourceId"));
        Assert.True(live.Body.IsNull("pendingVersion"));
        (await api.Get($"{path}/draft")).Expect(NotFound);
        Assert.Equal("NothingToPublish", (await api.Patch($"{path}/draft", new { releaseNotes = "x" })).Expect(Conflict).Code);
        Assert.Equal("NothingToPublish", (await api.Post($"{path}/publish")).Expect(Conflict).Code);

        // A version draft waits until it's published; only one at a time.
        var pending = (await api.Post($"{path}/versions", new { sourceId = clean.Id, releaseNotes = "Two" })).Expect(OK);
        Assert.Equal(1, pending["latestVersion"].I("versionNumber"));
        Assert.Equal(2, pending["pendingVersion"].I("versionNumber"));
        Assert.Equal("PendingVersionExists", (await api.Post($"{path}/versions", new { sourceId = clean.Id })).Expect(Conflict).Code);
        Assert.Equal(1, (await other.Get(path)).Expect(OK)["latestVersion"].I("versionNumber"));
        (await other.Get($"{path}/versions/2")).Expect(NotFound);
        Assert.Equal(2, (await api.Post($"{path}/publish")).Expect(OK)["latestVersion"].I("versionNumber"));
        Assert.Equal("changed later", (await other.Get($"{path}/versions/2")).Expect(OK)["content"].S("description"));

        // A one-step upload that fails its checks saves nothing.
        var before = (await api.Get("/api/users/me/postings")).Expect(OK).Body.I("totalCount");
        (await Publish(api, "Ability", ability.Id)).Expect(BadRequest);
        Assert.Equal(before, (await api.Get("/api/users/me/postings")).Expect(OK).Body.I("totalCount"));
    }
}
