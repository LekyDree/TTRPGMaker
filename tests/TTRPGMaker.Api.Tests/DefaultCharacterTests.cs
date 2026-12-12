using TTRPGMaker.Api.Tests.Infrastructure;
using Xunit;
using static System.Net.HttpStatusCode;

namespace TTRPGMaker.Api.Tests;

public class DefaultCharacterTests : ApiTest
{
    public DefaultCharacterTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Templates_categories_and_entries()
    {
        var api = await NewUser();
        var pkg = (await api.Post("/api/packages", new { name = "DC Test", description = (string?)null })).Expect(Created);
        var pkg2 = (await api.Post("/api/packages", new { name = "Other", description = (string?)null })).Expect(Created);
        var str = (await api.Post("/api/abilities", new { name = "Strength", description = (string?)null, packageId = pkg.Id })).Expect(Created);
        var dex = (await api.Post("/api/abilities", new { name = "Dexterity", description = (string?)null, packageId = pkg.Id })).Expect(Created);
        var hp = (await api.Post("/api/abilities", new { name = "Health", description = (string?)null, packageId = pkg.Id })).Expect(Created);
        var other = (await api.Post("/api/abilities", new { name = "Elsewhere", description = (string?)null, packageId = pkg2.Id })).Expect(Created);
        var lib = (await api.Post("/api/abilities", new { name = "Library", description = (string?)null })).Expect(Created);

        // ---- templates ----
        var P = $"/api/packages/{pkg.Id}/default-characters";
        var fighter = (await api.Post(P, new { name = "Fighter", description = "Hits things" })).Expect(Created);
        var wizard = (await api.Post(P, new { name = "Wizard", description = (string?)null })).Expect(Created);
        (await api.Post(P, new { name = "Fighter", description = (string?)null })).Expect(Conflict);
        var rogue = (await api.Post(P, new { name = "fighter", description = (string?)null })).Expect(Created); // case-sensitive
        (await api.Post(P, new { name = "  ", description = (string?)null })).Expect(BadRequest);
        (await api.Post(P, new { name = new string('x', 101), description = (string?)null })).Expect(BadRequest);

        var list = (await api.Get(P)).Expect(OK);
        Assert.Equal(new[] { "Fighter", "Wizard", "fighter" }, list.Names);
        Assert.Equal(new[] { 1, 2, 3 }, list.Array.Select(d => d.I("displayOrder")));

        var reordered = (await api.Put(P + "/order", new { ids = new[] { wizard.Id, rogue.Id, fighter.Id } })).Expect(OK);
        Assert.Equal(new[] { "Wizard", "fighter", "Fighter" }, reordered.Names);
        (await api.Put(P + "/order", new { ids = new[] { wizard.Id } })).Expect(BadRequest);
        Assert.Equal(3, (await api.Get($"/api/packages/{pkg.Id}")).Expect(OK)["defaultCharacterCount"].GetValue<int>());

        var D = $"/api/default-characters/{fighter.Id}";
        (await api.Patch(D, new { description = (string?)null })).Expect(OK);
        (await api.Patch(D, new { nmae = "x" })).Expect(BadRequest);
        (await api.Patch(D, new { name = "Wizard" })).Expect(Conflict);
        (await api.Put(D, new { name = "Fighter" })).Expect(BadRequest); // PUT is a full replace
        (await api.Put(D, new { name = "Fighter", description = "Full replace" })).Expect(OK);

        // ---- categories ----
        var combat = (await api.Post(D + "/categories", new { name = "Combat" })).Expect(Created);
        var stats = (await api.Post(D + "/categories", new { name = "Stats" })).Expect(Created);
        (await api.Post(D + "/categories", new { name = "Stats" })).Expect(Conflict);
        (await api.Post($"/api/default-characters/{wizard.Id}/categories", new { name = "Stats" })).Expect(Created);
        (await api.Put(D + $"/categories/{combat.Id}", new { name = "Fighting" })).Expect(OK);
        var categoryOrder = (await api.Put(D + "/categories/order", new { ids = new[] { stats.Id, combat.Id } })).Expect(OK);
        Assert.Equal(new[] { "Stats", "Fighting" }, categoryOrder.Names);

        // ---- entries ----
        var A = D + "/abilities";
        var e1 = (await api.Post(A, new { abilityId = str.Id, categoryId = stats.Id })).Expect(Created);
        var e2 = (await api.Post(A, new { abilityId = dex.Id, categoryId = stats.Id })).Expect(Created);
        var e3 = (await api.Post(A, new { abilityId = hp.Id })).Expect(Created);
        Assert.Equal("AlreadyInDefaultCharacter", (await api.Post(A, new { abilityId = str.Id })).Expect(Conflict).Code);
        (await api.Post(A, new { abilityId = other.Id })).Expect(BadRequest); // other package
        (await api.Post(A, new { abilityId = lib.Id })).Expect(BadRequest);   // library
        (await api.Post(A, new { abilityId = dex.Id, categoryId = NewId() })).Expect(BadRequest);
        (await api.Post(A, new { categoryId = (string?)null })).Expect(BadRequest);

        var groupOrder = (await api.Put(A + "/order", new { categoryId = stats.Id, ids = new[] { e2.Id, e1.Id } })).Expect(OK);
        Assert.Equal(new[] { "Dexterity", "Strength" }, groupOrder.Array.Select(e => e.S("abilityName")));

        var moved = (await api.Post(A + $"/{e2.Id}/move", new { categoryId = (string?)null })).Expect(OK);
        Assert.True(moved.Body.IsNull("categoryId"));
        Assert.Equal(2, moved.Body.I("displayOrder"));

        var template = (await api.Get(D)).Expect(OK);
        Assert.Equal(new[] { "Stats", "Fighting" }, template.Body.A("categories").Select(c => c.S("name")));
        Assert.Equal(new[] { "Strength:1" }, template.Body.A("categories")[0].A("abilities").Ordered("abilityName"));
        Assert.Equal(new[] { "Health:1", "Dexterity:2" }, template.Body.A("uncategorizedAbilities").Ordered("abilityName"));

        // ---- ability flows see template usage ----
        var deleteUsed = (await api.Delete($"/api/abilities/{hp.Id}")).Expect(Conflict);
        Assert.Equal("UsedInDefaultCharacters", deleteUsed.Code);
        Assert.Single(deleteUsed["usages"].AsArray());
        Assert.Equal("UsedInDefaultCharacters", (await api.Post($"/api/abilities/{dex.Id}/move", new { packageId = pkg2.Id })).Expect(Conflict).Code);

        // ---- deleting a category removes its entries, not the abilities ----
        (await api.Delete(D + $"/categories/{stats.Id}")).Expect(NoContent);
        template = (await api.Get(D)).Expect(OK);
        Assert.Equal(new[] { "Fighting:1" }, template.Body.A("categories").Ordered());
        Assert.Equal(new[] { "Health", "Dexterity" }, template.Body.A("uncategorizedAbilities").Select(e => e.S("abilityName")));
        (await api.Get($"/api/abilities/{str.Id}")).Expect(OK);

        (await api.Delete(A + $"/{e3.Id}")).Expect(NoContent);
        var entries = (await api.Get(A)).Expect(OK);
        Assert.Equal(new[] { "Dexterity:1" }, entries.Array.Ordered("abilityName"));

        // ---- deleting a template ----
        (await api.Delete(D)).Expect(NoContent);
        (await api.Get(D)).Expect(NotFound);
        var remaining = (await api.Get(P)).Expect(OK);
        Assert.Equal(new[] { "Wizard:1", "fighter:2" }, remaining.Array.Ordered());

        (await api.Delete($"/api/packages/{pkg.Id}")).Expect(NoContent);
        (await api.Delete($"/api/packages/{pkg2.Id}")).Expect(NoContent);
        (await api.Delete($"/api/abilities/{lib.Id}")).Expect(NoContent);
    }

    [Fact]
    public async Task Move_replacing_with_ReplaceWithMoved_repoints_entry_in_place()
    {
        var api = await NewUser();
        var p1 = (await api.Post("/api/packages", new { name = "A", description = (string?)null })).Expect(Created);
        var p2 = (await api.Post("/api/packages", new { name = "B", description = (string?)null })).Expect(Created);
        var old = (await api.Post("/api/abilities", new { name = "Size", description = (string?)null, packageId = p1.Id })).Expect(Created);
        var replacement = (await api.Post("/api/abilities", new { name = "Size", description = (string?)null, packageId = p2.Id })).Expect(Created);
        var dc = (await api.Post($"/api/packages/{p1.Id}/default-characters", new { name = "T", description = (string?)null })).Expect(Created);
        var cat = (await api.Post($"/api/default-characters/{dc.Id}/categories", new { name = "C" })).Expect(Created);
        var entry = (await api.Post($"/api/default-characters/{dc.Id}/abilities", new { abilityId = old.Id, categoryId = cat.Id })).Expect(Created);

        (await api.Post($"/api/abilities/{replacement.Id}/move?replaceExisting=true&defaultCharacters=ReplaceWithMoved", new { packageId = p1.Id })).Expect(OK);

        var template = (await api.Get($"/api/default-characters/{dc.Id}")).Expect(OK);
        var only = Assert.Single(template.Body.A("categories")[0].A("abilities"));
        Assert.Equal(replacement.Id, only.S("abilityId"));
        Assert.Equal(entry.Id, only.S("id"));
    }

    [Fact]
    public async Task Another_users_templates_are_not_found()
    {
        var owner = await NewUser();
        var pkg = (await owner.Post("/api/packages", new { name = "Mine", description = (string?)null })).Expect(Created);
        var dc = (await owner.Post($"/api/packages/{pkg.Id}/default-characters", new { name = "T", description = (string?)null })).Expect(Created);

        var stranger = await NewUser();
        (await stranger.Get($"/api/default-characters/{dc.Id}")).Expect(NotFound);
        (await stranger.Post($"/api/default-characters/{dc.Id}/categories", new { name = "X" })).Expect(NotFound);
        (await stranger.Get($"/api/packages/{pkg.Id}/default-characters")).Expect(NotFound);
    }
}
