using TTRPGMaker.Api.Tests.Infrastructure;
using Xunit;
using static System.Net.HttpStatusCode;

namespace TTRPGMaker.Api.Tests;

/// <summary>POST /api/abilities/{id}/copy and /move, with their ?replaceExisting and ?defaultCharacters choices.</summary>
public class AbilityTransferTests : ApiTest
{
    public AbilityTransferTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Copy_and_move_conflict_flows()
    {
        var api = await NewUser();
        var p1 = (await api.Post("/api/packages", new { name = "TR One", description = (string?)null })).Expect(Created);
        var p2 = (await api.Post("/api/packages", new { name = "TR Two", description = (string?)null })).Expect(Created);
        var a1 = (await api.Post("/api/abilities", new { name = "Blast", description = (string?)null, packageId = p1.Id })).Expect(Created);
        var a2 = (await api.Post("/api/abilities", new { name = "Blast", description = (string?)null, packageId = p2.Id })).Expect(Created);
        var t2 = (await api.Post($"/api/packages/{p2.Id}/default-characters", new { name = "T2", description = (string?)null })).Expect(Created);
        (await api.Post($"/api/default-characters/{t2.Id}/abilities", new { abilityId = a2.Id })).Expect(Created);

        Task<ApiResponse> Copy(string id, string query, string? packageId) => api.Post($"/api/abilities/{id}/copy{query}", new { packageId });
        Task<ApiResponse> Move(string id, string query, string? packageId) => api.Post($"/api/abilities/{id}/move{query}", new { packageId });

        // ---- copy ----
        var clash = (await Copy(a1.Id, "", p2.Id)).Expect(Conflict);
        Assert.Equal("NameConflict", clash.Code);
        Assert.Equal(a2.Id, clash.S("conflictingAbilityId"));
        Assert.Contains("?replaceExisting=true", clash.S("message"));
        Assert.Equal("Blast Copy", (await Copy(a1.Id, "", p1.Id)).Expect(Created).S("name"));

        var used = (await Copy(a1.Id, "?replaceExisting=true", p2.Id)).Expect(Conflict);
        Assert.Equal("UsedInDefaultCharacters", used.Code);
        Assert.Contains("?defaultCharacters=", used.S("message"));
        Assert.Single(used["usages"].AsArray());
        (await Copy(a1.Id, "?replaceExisting=true&defaultCharacters=Sideways", p2.Id)).Expect(BadRequest);

        var copy = (await Copy(a1.Id, "?replaceExisting=true&defaultCharacters=ReplaceWithMoved", p2.Id)).Expect(Created);
        var template = (await api.Get($"/api/default-characters/{t2.Id}")).Expect(OK);
        Assert.Equal(new[] { copy.Id }, template.Body.A("uncategorizedAbilities").Select(e => e.S("abilityId")));
        (await api.Get($"/api/abilities/{a2.Id}")).Expect(NotFound);

        // ---- move ----
        Assert.Equal(copy.Id, (await Move(a1.Id, "", p2.Id)).Expect(Conflict).S("conflictingAbilityId"));
        Assert.Equal("UsedInDefaultCharacters", (await Move(a1.Id, "?replaceExisting=true", p2.Id)).Expect(Conflict).Code);
        var moved = (await Move(a1.Id, "?replaceExisting=true&defaultCharacters=Remove", p2.Id)).Expect(OK);
        Assert.Equal(p2.Id, moved.S("packageId"));
        Assert.Empty((await api.Get($"/api/default-characters/{t2.Id}")).Expect(OK).Body.A("uncategorizedAbilities"));

        (await api.Post($"/api/abilities/{a1.Id}/move", new { })).Expect(BadRequest); // packageId is required (null = library)
        Assert.True((await Move(a1.Id, "", null)).Expect(OK).Body.IsNull("packageId"));
        (await Move(a1.Id, "", p2.Id)).Expect(OK);
    }

    [Fact]
    public async Task An_ability_a_character_has_cannot_be_replaced()
    {
        var api = await NewUser();
        var p1 = (await api.Post("/api/packages", new { name = "One", description = (string?)null })).Expect(Created);
        var p2 = (await api.Post("/api/packages", new { name = "Two", description = (string?)null })).Expect(Created);
        var a3 = (await api.Post("/api/abilities", new { name = "Held", description = (string?)null, packageId = p1.Id })).Expect(Created);
        var a4 = (await api.Post("/api/abilities", new { name = "Held", description = (string?)null, packageId = p2.Id })).Expect(Created);
        var ch = (await api.Post("/api/characters", new { name = "C" })).Expect(Created);
        (await api.Post($"/api/characters/{ch.Id}/abilities", new { sourceAbilityId = a4.Id })).Expect(Created);

        Assert.Equal("AbilityInUse", (await api.Post($"/api/abilities/{a3.Id}/move?replaceExisting=true", new { packageId = p2.Id })).Expect(Conflict).Code);
    }
}
