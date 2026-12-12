using TTRPGMaker.Api.Tests.Infrastructure;
using Xunit;
using static System.Net.HttpStatusCode;

namespace TTRPGMaker.Api.Tests;

public class ResolutionTests : ApiTest
{
    public ResolutionTests(ApiFactory factory) : base(factory)
    {
    }

    private sealed record Setup(
        ApiClient Api, ApiResponse Package, ApiResponse Strength, ApiResponse Attack,
        ApiResponse ScoreDef, ApiResponse ModifierDef, ApiResponse BonusDef, ApiResponse Hero);

    /// <summary>
    /// A package where Strength.Score (16) feeds Strength.Modifier, which feeds
    /// [Attack Roll].Bonus, and Score also picks [Attack Roll].Size (enum),
    /// plus a character made from it.
    /// </summary>
    private async Task<Setup> CreateSetup()
    {
        var api = await NewUser();
        var pkg = (await api.Post("/api/packages", new { name = "Res Test", description = (string?)null })).Expect(Created);
        var strength = (await api.Post("/api/abilities", new { name = "Strength", description = (string?)null, packageId = pkg.Id })).Expect(Created);
        var scoreDef = await api.AddAttribute(strength.Id, "Score", "Number", "16");
        var modDef = await api.AddAttribute(strength.Id, "Modifier", "Number", formula: "floor((this.[Score] - 10) / 2)");
        var attack = (await api.Post("/api/abilities", new { name = "Attack Roll", description = (string?)null, packageId = pkg.Id })).Expect(Created);
        var bonusDef = await api.AddAttribute(attack.Id, "Bonus", "Number", formula: "[Strength].[Modifier] + 2");
        var sizeDef = await api.AddAttribute(attack.Id, "Size", "Enum", formula: "if [Strength].[Score] > 17 then \"Large\" else \"Medium\"");
        foreach (var v in new[] { "Medium", "Large" })
        {
            (await api.Post($"/api/attributes/{sizeDef.Id}/enum-options", new { value = v })).Expect(Created);
        }

        var tpl = (await api.Post($"/api/packages/{pkg.Id}/default-characters", new { name = "T", description = (string?)null })).Expect(Created);
        (await api.Post($"/api/default-characters/{tpl.Id}/abilities", new { abilityId = strength.Id })).Expect(Created);
        (await api.Post($"/api/default-characters/{tpl.Id}/abilities", new { abilityId = attack.Id })).Expect(Created);
        var hero = (await api.Post("/api/characters", new { name = "Hero", defaultCharacterId = tpl.Id })).Expect(Created);
        return new Setup(api, pkg, strength, attack, scoreDef, modDef, bonusDef, hero);
    }

    private static async Task<Dictionary<string, Dictionary<string, System.Text.Json.Nodes.JsonNode>>> Sheet(ApiClient api, string characterId)
    {
        var sheet = (await api.Get($"/api/characters/{characterId}")).Expect(OK).Body;
        return sheet!.A("categories").SelectMany(c => c!.A("abilities")).Concat(sheet.A("uncategorizedAbilities"))
            .ToDictionary(a => a.S("name")!, a => a.AttributesByName());
    }

    private static string Value(string attributeId) => $"/api/attribute-instances/{attributeId}/value";

    private static object Attr(string name, string type, string? formula) =>
        new { name, description = (string?)null, type, formula, isDisplayedInCard = false };

    [Fact]
    public async Task Old_unbracketed_syntax_is_rejected_with_a_hint()
    {
        var api = await NewUser();
        var lib = (await api.Post("/api/abilities", new { name = "Lib", description = (string?)null })).Expect(Created);
        var response = (await api.Post($"/api/abilities/{lib.Id}/attributes", new
        {
            name = "Old", description = (string?)null, type = "Number", defaultValue = (string?)null, formula = "Strength.Score + 1", isDisplayedInCard = false,
        })).Expect(BadRequest);
        Assert.Contains("[Strength].[Score]", response.Text);
    }

    [Fact]
    public async Task Values_are_computed_when_a_character_is_created()
    {
        var s = await CreateSetup();
        var st = s.Hero.Body.FindAbility("Strength").AttributesByName();
        var at = s.Hero.Body.FindAbility("Attack Roll").AttributesByName();
        Assert.Equal(("3", "5", "Medium"), (st["Modifier"].S("value"), at["Bonus"].S("value"), at["Size"].S("value")));
        Assert.All(st.Values.Concat(at.Values), a => Assert.True(a.IsNull("formulaError")));
    }

    [Fact]
    public async Task Setting_a_value_recomputes_downstream_and_returns_the_changes()
    {
        var s = await CreateSetup();
        var api = s.Api;
        var st = s.Hero.Body.FindAbility("Strength").AttributesByName();
        var at = s.Hero.Body.FindAbility("Attack Roll").AttributesByName();
        var scoreId = st["Score"].S("id")!;

        var changes = (await api.Put(Value(scoreId), new { value = "+18.0" })).Expect(OK);
        var changed = changes.Array.ToDictionary(c => c.S("id")!, c => c.S("value"));
        Assert.Equal(new Dictionary<string, string?>
        {
            [scoreId] = "18",
            [st["Modifier"].S("id")!] = "4",
            [at["Bonus"].S("id")!] = "6",
            [at["Size"].S("id")!] = "Large",
        }, changed);

        // Nothing else changes, but the edited attribute is always listed.
        Assert.Equal(new[] { scoreId }, (await api.Put(Value(scoreId), new { value = "18" })).Expect(OK).Array.Select(c => c.S("id")));

        (await api.Put(Value(scoreId), new { value = "abc" })).Expect(BadRequest);
        (await api.Put(Value(st["Modifier"].S("id")!), new { value = "1" })).Expect(BadRequest); // formula attribute
        (await api.Put(Value(scoreId), new { })).Expect(BadRequest);                             // value is required
        (await api.Put(Value(NewId()), new { value = "1" })).Expect(NotFound);
        (await (await NewUser()).Put(Value(scoreId), new { value = "1" })).Expect(NotFound);
    }

    [Fact]
    public async Task Values_are_validated_by_type()
    {
        var s = await CreateSetup();
        var api = s.Api;
        var misc = (await api.Post($"/api/characters/{s.Hero.Id}/abilities", new { name = "Misc" })).Expect(Created);
        var M = $"/api/ability-instances/{misc.Id}/attributes";
        var flag = (await api.Post(M, Attr("Flag", "Boolean", null))).Expect(Created);
        var mood = (await api.Post(M, Attr("Mood", "Enum", null))).Expect(Created);

        (await api.Put(Value(mood.Id), new { value = "Happy" })).Expect(BadRequest); // no options yet
        (await api.Post($"/api/attribute-instances/{mood.Id}/enum-options", new { value = "Happy" })).Expect(Created);
        (await api.Post($"/api/attribute-instances/{mood.Id}/enum-options", new { value = "Sad" })).Expect(Created);
        (await api.Put(Value(mood.Id), new { value = "Angry" })).Expect(BadRequest);
        (await api.Put(Value(mood.Id), new { value = "Sad" })).Expect(OK);
        Assert.Equal("true", (await api.Put(Value(flag.Id), new { value = "TRUE" })).Expect(OK)[0].S("value"));
    }

    [Fact]
    public async Task Formula_errors_are_stored_propagated_and_cleared()
    {
        var s = await CreateSetup();
        var api = s.Api;
        var C = $"/api/characters/{s.Hero.Id}";
        var misc = (await api.Post(C + "/abilities", new { name = "Misc" })).Expect(Created);
        var M = $"/api/ability-instances/{misc.Id}/attributes";

        // A missing reference saves, with an error and no value; the error flows downstream.
        var broken = (await api.Post(M, Attr("Broken", "Number", "[Dexterity].[Score] * 2"))).Expect(Created);
        Assert.True(broken.Body.IsNull("value"));
        Assert.Contains("couldn't find an ability named [Dexterity]", broken.S("formulaError"));
        var down = (await api.Post(M, Attr("Down", "Number", "this.[Broken] + 1"))).Expect(Created);
        Assert.True(down.Body.IsNull("value"));
        Assert.Contains("which has an error", down.S("formulaError"));

        // Adding the missing ability fixes both.
        var dex = (await api.Post(C + "/abilities", new { name = "Dexterity" })).Expect(Created);
        (await api.Post($"/api/ability-instances/{dex.Id}/attributes", Attr("Score", "Number", null))).Expect(Created);
        var sheet = await Sheet(api, s.Hero.Id);
        Assert.Equal("0", sheet["Misc"]["Broken"].S("value"));
        Assert.True(sheet["Misc"]["Broken"].IsNull("formulaError"));
        Assert.Equal("1", sheet["Misc"]["Down"].S("value"));

        // Downstream across abilities.
        var changes = (await api.Put(Value(sheet["Dexterity"]["Score"].S("id")!), new { value = "7" })).Expect(OK);
        Assert.Equal(new[] { "14", "15", "7" }, changes.Array.Select(c => c.S("value")).Order());

        // Circular references.
        (await api.Post(M, Attr("CycleA", "Number", "this.[CycleB] + 1"))).Expect(Created);
        var cycleB = (await api.Post(M, Attr("CycleB", "Number", "this.[CycleA] + 1"))).Expect(Created);
        sheet = await Sheet(api, s.Hero.Id);
        Assert.Contains("circular reference", sheet["Misc"]["CycleA"].S("formulaError"));
        Assert.Contains("circular reference", sheet["Misc"]["CycleB"].S("formulaError"));
        (await api.Patch(M + "/" + cycleB.Id, new { formula = "5" })).Expect(OK);
        sheet = await Sheet(api, s.Hero.Id);
        Assert.Equal(("6", "5"), (sheet["Misc"]["CycleA"].S("value"), sheet["Misc"]["CycleB"].S("value")));
        Assert.True(sheet["Misc"]["CycleA"].IsNull("formulaError"));

        // Wrong result types.
        var typed = (await api.Post(M, Attr("Typed", "Boolean", "1 + 1"))).Expect(Created);
        Assert.True(typed.Body.IsNull("value"));
        Assert.Contains("expects true/false", typed.S("formulaError"));
        var pick = (await api.Post(M, Attr("Pick", "Enum", "\"Huge\""))).Expect(Created);
        Assert.True(pick.Body.IsNull("value"));
        Assert.Contains("not one of this attribute's options", pick.S("formulaError"));
        (await api.Post($"/api/attribute-instances/{pick.Id}/enum-options", new { value = "Huge" })).Expect(Created);
        Assert.Equal("Huge", (await Sheet(api, s.Hero.Id))["Misc"]["Pick"].S("value"));

        // Deleting a referenced ability breaks its dependents again.
        (await api.Delete($"/api/ability-instances/{dex.Id}")).Expect(NoContent);
        Assert.False((await Sheet(api, s.Hero.Id))["Misc"]["Broken"].IsNull("formulaError"));
    }

    [Fact]
    public async Task Renaming_an_ability_instance_used_in_formulas()
    {
        var s = await CreateSetup();
        var api = s.Api;
        var I = "/api/ability-instances/" + s.Hero.Body.FindAbility("Strength").S("id");

        var conflict = (await api.Patch(I, new { name = "Might" })).Expect(Conflict);
        Assert.Equal("UsedInFormulas", conflict.Code);
        Assert.Equal(new[] { "Bonus", "Size" }, conflict["formulaUsages"].AsArray().Select(u => u.S("attributeName")).Order());

        (await api.Patch(I + "?formulas=Rewrite", new { name = "Might" })).Expect(OK);
        var sheet = await Sheet(api, s.Hero.Id);
        Assert.Equal("[Might].[Modifier] + 2", sheet["Attack Roll"]["Bonus"].S("formula"));
        Assert.Equal("5", sheet["Attack Roll"]["Bonus"].S("value"));
        Assert.Equal("floor((this.[Score] - 10) / 2)", sheet["Might"]["Modifier"].S("formula")); // this.[...] untouched

        (await api.Put(I + "?formulas=Keep", new { name = "Brawn", description = (string?)null })).Expect(OK);
        sheet = await Sheet(api, s.Hero.Id);
        Assert.Equal("[Might].[Modifier] + 2", sheet["Attack Roll"]["Bonus"].S("formula"));
        Assert.True(sheet["Attack Roll"]["Bonus"].IsNull("value"));
        Assert.Contains("[Might]", sheet["Attack Roll"]["Bonus"].S("formulaError"));

        (await api.Patch(I, new { name = "Might" })).Expect(OK); // nothing references "Brawn"
        Assert.Equal("5", (await Sheet(api, s.Hero.Id))["Attack Roll"]["Bonus"].S("value"));
        (await api.Patch(I + "?formulas=Sideways", new { name = "X" })).Expect(BadRequest);
    }

    [Fact]
    public async Task Renaming_an_attribute_instance_used_in_formulas()
    {
        var s = await CreateSetup();
        var api = s.Api;
        var strength = s.Hero.Body.FindAbility("Strength")!;
        var score = strength.AttributesByName()["Score"];
        var T = $"/api/ability-instances/{strength.S("id")}/attributes/{score.S("id")}";

        var conflict = (await api.Patch(T, new { name = "Base" })).Expect(Conflict);
        Assert.Equal(new[] { "Modifier", "Size" }, conflict["formulaUsages"].AsArray().Select(u => u.S("attributeName")).Order());

        (await api.Patch(T + "?formulas=Rewrite", new { name = "Base" })).Expect(OK);
        var sheet = await Sheet(api, s.Hero.Id);
        Assert.Equal("floor((this.[Base] - 10) / 2)", sheet["Strength"]["Modifier"].S("formula"));
        Assert.Equal("3", sheet["Strength"]["Modifier"].S("value"));
        Assert.StartsWith("if [Strength].[Base] > 17", sheet["Attack Roll"]["Size"].S("formula"));
        Assert.Equal("Medium", sheet["Attack Roll"]["Size"].S("value"));

        (await api.Patch(T, new { description = "no rename" })).Expect(OK); // not a rename: no choice needed
    }

    [Fact]
    public async Task Renaming_package_definitions_rewrites_package_formulas_only()
    {
        var s = await CreateSetup();
        var api = s.Api;

        var conflict = (await api.Patch($"/api/abilities/{s.Strength.Id}", new { name = "Power" })).Expect(Conflict);
        Assert.Equal("UsedInFormulas", conflict.Code);
        Assert.Equal(new[] { "Bonus", "Size" }, conflict["formulaUsages"].AsArray().Select(u => u.S("attributeName")).Order());
        (await api.Patch($"/api/abilities/{s.Strength.Id}?formulas=Rewrite", new { name = "Power" })).Expect(OK);
        Assert.Equal("[Power].[Modifier] + 2",
            (await api.Get($"/api/abilities/{s.Attack.Id}/attributes/{s.BonusDef.Id}")).Expect(OK).S("formula"));

        var rename = new { name = "Value", description = (string?)null, type = "Number", defaultValue = "16", formula = (string?)null, isDisplayedInCard = true };
        (await api.Put($"/api/abilities/{s.Strength.Id}/attributes/{s.ScoreDef.Id}", rename)).Expect(Conflict);
        (await api.Put($"/api/abilities/{s.Strength.Id}/attributes/{s.ScoreDef.Id}?formulas=Rewrite", rename)).Expect(OK);
        Assert.Equal("floor((this.[Value] - 10) / 2)",
            (await api.Get($"/api/abilities/{s.Strength.Id}/attributes/{s.ModifierDef.Id}")).Expect(OK).S("formula"));

        // Characters keep their own snapshot.
        Assert.Equal("[Strength].[Modifier] + 2", (await Sheet(api, s.Hero.Id))["Attack Roll"]["Bonus"].S("formula"));
    }

    [Fact]
    public async Task Library_renames_never_touch_formulas()
    {
        var api = await NewUser();
        var a = (await api.Post("/api/abilities", new { name = "Lib A", description = (string?)null })).Expect(Created);
        await api.AddAttribute(a.Id, "X", "Number", "1");
        var b = (await api.Post("/api/abilities", new { name = "Lib B", description = (string?)null })).Expect(Created);
        await api.AddAttribute(b.Id, "Y", "Number", formula: "[Lib A].[X] + 1");

        (await api.Patch($"/api/abilities/{a.Id}", new { name = "Lib C" })).Expect(OK);
        Assert.Equal("[Lib A].[X] + 1", (await api.Get($"/api/abilities/{b.Id}/attributes")).Expect(OK)[0].S("formula"));
    }
}
