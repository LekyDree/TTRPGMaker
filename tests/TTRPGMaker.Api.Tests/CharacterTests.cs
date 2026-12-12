using TTRPGMaker.Api.Tests.Infrastructure;
using Xunit;
using static System.Net.HttpStatusCode;

namespace TTRPGMaker.Api.Tests;

public class CharacterTests : ApiTest
{
    public CharacterTests(ApiFactory factory) : base(factory)
    {
    }

    private sealed record Setup(ApiClient Api, ApiResponse Package, ApiResponse Strength, ApiResponse Size, ApiResponse Fireball, ApiResponse Template);

    /// <summary>A package with Strength (Score, Modifier formula) and Size (enum), a library Fireball, and a Fighter template.</summary>
    private async Task<Setup> CreateSetup()
    {
        var api = await NewUser();
        var pkg = (await api.Post("/api/packages", new { name = "CH Test", description = (string?)null })).Expect(Created);
        var strength = (await api.Post("/api/abilities", new { name = "Strength", description = "Raw power", packageId = pkg.Id })).Expect(Created);
        await api.AddAttribute(strength.Id, "Score", "Number", "10");
        await api.AddAttribute(strength.Id, "Modifier", "Number", formula: "floor((this.[Score] - 10) / 2)");
        var size = (await api.Post("/api/abilities", new { name = "Size", description = (string?)null, packageId = pkg.Id })).Expect(Created);
        var sizeAttr = await api.AddAttribute(size.Id, "Category", "Enum");
        foreach (var v in new[] { "Small", "Medium", "Large" })
        {
            (await api.Post($"/api/attributes/{sizeAttr.Id}/enum-options", new { value = v })).Expect(Created);
        }

        var fireball = (await api.Post("/api/abilities", new { name = "Fireball", description = "Boom" })).Expect(Created);
        await api.AddAttribute(fireball.Id, "Damage", "String", "8d6");

        var tpl = (await api.Post($"/api/packages/{pkg.Id}/default-characters", new { name = "Fighter", description = (string?)null })).Expect(Created);
        var tcat = (await api.Post($"/api/default-characters/{tpl.Id}/categories", new { name = "Stats" })).Expect(Created);
        (await api.Post($"/api/default-characters/{tpl.Id}/abilities", new { abilityId = strength.Id, categoryId = tcat.Id })).Expect(Created);
        (await api.Post($"/api/default-characters/{tpl.Id}/abilities", new { abilityId = size.Id })).Expect(Created);
        return new Setup(api, pkg, strength, size, fireball, tpl);
    }

    [Fact]
    public async Task Creating_listing_renaming_and_deleting_characters()
    {
        var (api, pkg, strength, _, _, tpl) = await CreateSetup();

        var hero = (await api.Post("/api/characters", new { name = "Hero", defaultCharacterId = tpl.Id })).Expect(Created);
        Assert.Equal(pkg.Id, hero.S("packageId"));
        Assert.Equal(tpl.Id, hero.S("defaultCharacterId"));
        Assert.Equal(new[] { "Stats" }, hero.Body.A("categories").Select(c => c.S("name")));

        var st = hero.Body.FindAbility("Strength");
        Assert.Equal(hero.Body.A("categories")[0].S("id"), st.S("categoryId"));
        Assert.Equal(strength.Id, st.S("sourceId"));
        var stAttrs = st.AttributesByName();
        Assert.Equal("10", stAttrs["Score"].S("value"));
        Assert.Equal("0", stAttrs["Modifier"].S("value"));
        Assert.Equal("floor((this.[Score] - 10) / 2)", stAttrs["Modifier"].S("formula"));

        var sz = hero.Body.FindAbility("Size");
        Assert.True(sz.IsNull("categoryId"));
        Assert.Equal("Small", sz.A("attributes")[0].S("value"));
        Assert.Equal(new[] { "Small", "Medium", "Large" }, sz.A("attributes")[0].A("enumOptions").Select(o => o.S("value")));

        var solo = (await api.Post("/api/characters", new { name = "Solo" })).Expect(Created);
        Assert.True(solo.Body.IsNull("packageId"));
        Assert.Empty(solo.Body.A("categories"));
        Assert.Empty(solo.Body.A("uncategorizedAbilities"));

        var dup = (await api.Post("/api/characters", new { name = "Hero" })).Expect(Created); // names needn't be unique
        (await api.Post("/api/characters", new { name = " " })).Expect(BadRequest);
        (await api.Post("/api/characters", new { name = "X", defaultCharacterId = NewId() })).Expect(BadRequest);

        Assert.Equal(new[] { "Hero", "Hero", "Solo" }, (await api.Get("/api/characters")).Expect(OK).Names);
        Assert.Equal(new[] { hero.Id }, (await api.Get($"/api/characters?packageId={pkg.Id}")).Expect(OK).Array.Select(c => c.S("id")));

        (await api.Put($"/api/characters/{solo.Id}", new { name = "Lone Wolf" })).Expect(OK);
        (await api.Put($"/api/characters/{solo.Id}", new { })).Expect(BadRequest);
        (await api.Delete($"/api/characters/{dup.Id}")).Expect(NoContent);
    }

    [Fact]
    public async Task Categories_abilities_attributes_and_enum_options()
    {
        var (api, pkg, strength, _, fireball, tpl) = await CreateSetup();
        var hero = (await api.Post("/api/characters", new { name = "Hero", defaultCharacterId = tpl.Id })).Expect(Created);
        var st = hero.Body.FindAbility("Strength")!;
        var C = $"/api/characters/{hero.Id}";

        // ---- categories ----
        var combat = (await api.Post(C + "/categories", new { name = "Combat" })).Expect(Created);
        (await api.Post(C + "/categories", new { name = "Combat" })).Expect(Conflict);
        (await api.Put(C + $"/categories/{combat.Id}", new { name = "Fighting" })).Expect(OK);
        var statsId = hero.Body.A("categories")[0].S("id")!;
        Assert.Equal(new[] { "Fighting", "Stats" }, (await api.Put(C + "/categories/order", new { ids = new[] { combat.Id, statsId } })).Expect(OK).Names);

        // ---- adding abilities ----
        var A = C + "/abilities";
        var fb = (await api.Post(A, new { sourceAbilityId = fireball.Id })).Expect(Created);
        Assert.Equal("8d6", fb.Body.A("attributes")[0].S("value"));
        Assert.True(fb.Body.IsNull("categoryId"));
        Assert.Equal(2, fb.Body.I("displayOrder"));

        var clash = (await api.Post(A, new { sourceAbilityId = fireball.Id })).Expect(Conflict);
        Assert.Equal("NameConflict", clash.Code);
        Assert.Equal(fb.Id, clash.S("conflictingAbilityId"));
        Assert.Contains("?onNameConflict=", clash.Text);
        (await api.Post(A + "?onNameConflict=Sideways", new { sourceAbilityId = fireball.Id })).Expect(BadRequest);

        var fb2 = (await api.Post(A + "?onNameConflict=KeepBoth", new { sourceAbilityId = fireball.Id })).Expect(Created);
        var fb3 = (await api.Post(A + "?onNameConflict=KeepBoth", new { sourceAbilityId = fireball.Id })).Expect(Created);
        Assert.Equal(("Fireball (2)", "Fireball (3)"), (fb2.S("name"), fb3.S("name")));

        (await api.Post(A + "?onNameConflict=KeepBoth", new { name = new string('x', 100) })).Expect(Created);
        var long2 = (await api.Post(A + "?onNameConflict=KeepBoth", new { name = new string('x', 100) })).Expect(Created);
        Assert.Equal(100, long2.S("name")!.Length); // trimmed to fit the suffix
        Assert.EndsWith(" (2)", long2.S("name"));

        // Replace: the new Strength takes the old one's category and position, ignoring the requested category.
        var replaced = (await api.Post(A + "?onNameConflict=Replace", new { sourceAbilityId = strength.Id, categoryId = combat.Id })).Expect(Created);
        Assert.NotEqual(st.S("id"), replaced.Id);
        Assert.Equal(statsId, replaced.S("categoryId"));
        Assert.Equal(st.I("displayOrder"), replaced.Body.I("displayOrder"));
        (await api.Get($"/api/ability-instances/{st.S("id")}")).Expect(NotFound);

        (await api.Post(A, new { sourceAbilityId = fireball.Id, name = "Other" })).Expect(BadRequest);
        (await api.Post(A, new { sourceAbilityId = NewId() })).Expect(BadRequest);
        (await api.Post(A, new { description = "no name" })).Expect(BadRequest);
        var custom = (await api.Post(A, new { name = "Lucky", description = "Custom", categoryId = combat.Id })).Expect(Created);
        Assert.True(custom.Body.IsNull("sourceId"));
        Assert.Equal(combat.Id, custom.S("categoryId"));
        Assert.Empty(custom.Body.A("attributes"));
        (await api.Post(A, new { name = "Nope", categoryId = NewId() })).Expect(BadRequest);

        // ---- editing, moving, ordering ----
        var I = "/api/ability-instances/";
        (await api.Patch(I + fb3.Id, new { name = "Fireball" })).Expect(Conflict);
        (await api.Patch(I + fb3.Id, new { name = "Big Fireball", description = (string?)null })).Expect(OK);
        (await api.Put(I + fb3.Id, new { name = "Big Fireball" })).Expect(BadRequest);
        var moved = (await api.Post(I + fb2.Id + "/move", new { categoryId = combat.Id })).Expect(OK);
        Assert.Equal(combat.Id, moved.S("categoryId"));
        Assert.Equal(2, moved.Body.I("displayOrder"));
        Assert.Equal(new[] { "Fireball (2)", "Lucky" },
            (await api.Put(A + "/order", new { categoryId = combat.Id, ids = new[] { fb2.Id, custom.Id } })).Expect(OK).Names);
        var uncategorized = (await api.Get(C)).Expect(OK).Body.A("uncategorizedAbilities");
        Assert.Equal(Enumerable.Range(1, uncategorized.Count), uncategorized.Select(a => a.I("displayOrder")));
        (await api.Delete(I + long2.Id)).Expect(NoContent);

        // ---- attributes on an instance ----
        var T = I + custom.Id + "/attributes";
        var luck = (await api.Post(T, new { name = "Luck", description = (string?)null, type = "Number", formula = (string?)null, isDisplayedInCard = true })).Expect(Created);
        Assert.Equal("0", luck.S("value"));
        (await api.Post(T, new { name = "Luck", description = (string?)null, type = "Number", formula = (string?)null, isDisplayedInCard = false })).Expect(Conflict);
        (await api.Post(T, new { name = "Bad", description = (string?)null, type = "Number", formula = "1 +", isDisplayedInCard = false })).Expect(BadRequest);
        var half = (await api.Post(T, new { name = "Half", description = (string?)null, type = "Number", formula = "this.[Luck] / 2", isDisplayedInCard = false })).Expect(Created);
        Assert.Equal("0", half.S("value"));
        Assert.True(half.Body.IsNull("formulaError"));

        Assert.Equal("false", (await api.Patch(T + "/" + luck.Id, new { type = "Boolean" })).Expect(OK).S("value"));
        var noFormula = (await api.Patch(T + "/" + half.Id, new { formula = (string?)null })).Expect(OK);
        Assert.Equal("0", noFormula.S("value"));
        Assert.True(noFormula.Body.IsNull("formula"));
        var text = (await api.Put(T + "/" + half.Id, new { name = "Half", description = "d", type = "String", formula = "\"a\" & \"b\"", isDisplayedInCard = true })).Expect(OK);
        Assert.Equal("ab", text.S("value"));
        (await api.Patch(T + "/" + luck.Id, new { value = "true" })).Expect(BadRequest); // values use PUT .../value
        (await api.Put(T + "/order", new { ids = new[] { half.Id, luck.Id } })).Expect(OK);

        // ---- enum options on an instance ----
        var mood = (await api.Post(T, new { name = "Mood", description = (string?)null, type = "Enum", formula = (string?)null, isDisplayedInCard = true })).Expect(Created);
        Assert.True(mood.Body.IsNull("value"));
        var O = $"/api/attribute-instances/{mood.Id}/enum-options";
        (await api.Post($"/api/attribute-instances/{luck.Id}/enum-options", new { value = "x" })).Expect(BadRequest);
        var happy = (await api.Post(O, new { value = "Happy" })).Expect(Created);
        var sad = (await api.Post(O, new { value = "Sad" })).Expect(Created);
        (await api.Post(O, new { value = "happy" })).Expect(Conflict);
        Assert.Equal("Happy", (await api.Get(T + "/" + mood.Id)).Expect(OK).S("value"));
        (await api.Put(O + "/" + happy.Id, new { value = "Glad" })).Expect(OK);
        Assert.Equal("Glad", (await api.Get(T + "/" + mood.Id)).Expect(OK).S("value"));
        (await api.Put(O + "/order", new { ids = new[] { sad.Id, happy.Id } })).Expect(OK);
        (await api.Delete(O + "/" + happy.Id)).Expect(NoContent);
        Assert.Equal("Sad", (await api.Get(T + "/" + mood.Id)).Expect(OK).S("value"));
        var asText = (await api.Patch(T + "/" + mood.Id, new { type = "String" })).Expect(OK);
        Assert.Empty(asText.Body.A("enumOptions"));
        Assert.True(asText.Body.IsNull("value"));
        (await api.Delete(T + "/" + luck.Id)).Expect(NoContent);

        // ---- interactions with definitions and packages ----
        (await api.Delete($"/api/abilities/{fireball.Id}")).Expect(Conflict);
        (await api.Delete($"/api/packages/{pkg.Id}")).Expect(Conflict);
        (await api.Delete($"/api/default-characters/{tpl.Id}")).Expect(NoContent);
        var sheet = (await api.Get(C)).Expect(OK);
        Assert.True(sheet.Body.IsNull("defaultCharacterId"));
        Assert.Equal(pkg.Id, sheet.S("packageId"));

        // ---- deleting a category removes its abilities ----
        (await api.Delete(C + $"/categories/{combat.Id}")).Expect(NoContent);
        (await api.Get(I + custom.Id)).Expect(NotFound);
        Assert.Equal(new[] { "Stats:1" }, (await api.Get(C)).Expect(OK).Body.A("categories").Ordered());

        // ---- cleanup shows what becomes deletable ----
        (await api.Delete(C)).Expect(NoContent);
        (await api.Delete($"/api/abilities/{fireball.Id}")).Expect(NoContent);
        (await api.Delete($"/api/packages/{pkg.Id}")).Expect(NoContent);
    }

    [Fact]
    public async Task Another_users_characters_are_not_found()
    {
        var (owner, _, _, _, fireball, tpl) = await CreateSetup();
        var hero = (await owner.Post("/api/characters", new { name = "Hero", defaultCharacterId = tpl.Id })).Expect(Created);
        var ability = (await owner.Post($"/api/characters/{hero.Id}/abilities", new { sourceAbilityId = fireball.Id })).Expect(Created);

        var stranger = await NewUser();
        (await stranger.Get($"/api/characters/{hero.Id}")).Expect(NotFound);
        (await stranger.Get($"/api/ability-instances/{ability.Id}")).Expect(NotFound);
        (await stranger.Get($"/api/ability-instances/{ability.Id}/attributes")).Expect(NotFound);
        (await stranger.Post("/api/characters", new { name = "Thief", defaultCharacterId = tpl.Id })).Expect(BadRequest);
        var mine = (await stranger.Post("/api/characters", new { name = "Mine" })).Expect(Created);
        (await stranger.Post($"/api/characters/{mine.Id}/abilities", new { sourceAbilityId = fireball.Id })).Expect(BadRequest);
    }
}
