using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Tests.Infrastructure;
using Xunit;
using static System.Net.HttpStatusCode;

namespace TTRPGMaker.Api.Tests;

public class GroupTests : ApiTest
{
    public GroupTests(ApiFactory factory) : base(factory)
    {
    }

    private static async Task<string> NewGroup(ApiClient owner, string name = "The Table") =>
        (await owner.Post("/api/groups", new { name, description = "Thursday nights" })).Expect(Created).Id;

    /// <summary>Makes a code with the GM and joins with it.</summary>
    private static async Task Join(ApiClient gm, ApiClient user, string groupId)
    {
        var code = (await gm.Post($"/api/groups/{groupId}/invite-codes")).Expect(Created).S("code")!;
        (await user.Post($"/api/invite-codes/{code}/accept")).Expect(OK);
    }

    private static async Task<List<JsonNode>> Notifications(ApiClient api, string type) =>
        (await api.Get("/api/notifications")).Expect(OK).Array
            .Where(n => n.S("type") == type)
            .Select(n => n!)
            .ToList();

    private static async Task<JsonNode> Member(ApiClient api, string groupId, string userId) =>
        (await api.Get($"/api/groups/{groupId}/members/{userId}")).Expect(OK).Body!;

    [Fact]
    public async Task Groups_are_private_and_only_gms_and_owners_change_them()
    {
        var owner = await NewUser();
        var player = await NewUser();
        var stranger = await NewUser();

        (await owner.Post("/api/groups", new { name = " " })).Expect(BadRequest);
        (await owner.Post("/api/groups", new { name = new string('x', 101) })).Expect(BadRequest);
        var created = (await owner.Post("/api/groups", new { name = "The Table", description = "Thursday nights" })).Expect(Created);
        var id = created.Id;
        Assert.Equal("Gm", created["me"].S("role"));
        Assert.True(created["me"]["isOwner"]!.GetValue<bool>());
        Assert.True(created["me"].IsNull("playerRole"));
        Assert.Equal(owner.Username, created["owner"].S("username"));
        Assert.Equal(1, created.Body.I("memberCount"));
        Assert.False(created["isOrphaned"].GetValue<bool>());

        // Every group starts with its default "Player" role.
        var roles = (await owner.Get($"/api/groups/{id}/player-roles")).Expect(OK);
        Assert.Equal(new[] { "Player" }, roles.Names);
        Assert.True(roles[0]["isDefault"]!.GetValue<bool>());

        // Non-members see nothing.
        (await stranger.Get($"/api/groups/{id}")).Expect(NotFound);
        (await stranger.Get($"/api/groups/{id}/members")).Expect(NotFound);
        (await stranger.Put($"/api/groups/{id}", new { name = "Mine", description = (string?)null })).Expect(NotFound);
        Assert.Empty((await stranger.Get("/api/groups")).Expect(OK).Array);

        await Join(owner, player, id);
        var asPlayer = (await player.Get($"/api/groups/{id}")).Expect(OK);
        Assert.Equal("Player", asPlayer["me"].S("role"));
        Assert.Equal("Player", asPlayer["me"]["playerRole"].S("name"));
        Assert.Equal(2, asPlayer.Body.I("memberCount"));
        Assert.Equal(new[] { "The Table" }, (await player.Get("/api/groups")).Expect(OK).Names);

        // Players can't change the group or delete it.
        Assert.Equal("NotGm", (await player.Put($"/api/groups/{id}", new { name = "Mine", description = (string?)null })).Expect(Forbidden).Code);
        Assert.Equal("NotGm", (await player.Patch($"/api/groups/{id}", new { name = "Mine" })).Expect(Forbidden).Code);
        Assert.Equal("NotOwner", (await player.Delete($"/api/groups/{id}")).Expect(Forbidden).Code);

        // PUT is a full replace; PATCH changes what's sent.
        (await owner.Put($"/api/groups/{id}", new { name = "Renamed" })).Expect(BadRequest);
        var put = (await owner.Put($"/api/groups/{id}", new { name = "Renamed", description = (string?)null })).Expect(OK);
        Assert.True(put.Body.IsNull("description"));
        var patched = (await owner.Patch($"/api/groups/{id}", new { description = "Fridays now" })).Expect(OK);
        Assert.Equal("Renamed", patched.S("name"));
        Assert.Equal("Fridays now", patched.S("description"));
        (await owner.Patch($"/api/groups/{id}", new { colour = "red" })).Expect(BadRequest);

        // A GM who isn't the owner can rename it but not delete it.
        (await owner.Put($"/api/groups/{id}/members/{player.UserId}/role", new { role = "Gm" })).Expect(OK);
        (await player.Patch($"/api/groups/{id}", new { name = "GM's name" })).Expect(OK);
        Assert.Equal("NotOwner", (await player.Delete($"/api/groups/{id}")).Expect(Forbidden).Code);

        (await owner.Delete($"/api/groups/{id}")).Expect(NoContent);
        (await owner.Get($"/api/groups/{id}")).Expect(NotFound);
        (await player.Get($"/api/groups/{id}")).Expect(NotFound);
    }

    [Fact]
    public async Task Username_invites_can_be_accepted_declined_and_canceled()
    {
        var owner = await NewUser();
        var invitee = await NewUser();
        var other = await NewUser();
        var id = await NewGroup(owner);

        (await owner.Post($"/api/groups/{id}/invites", new { username = "no-such-user-" + NewId() })).Expect(BadRequest);
        (await owner.Post($"/api/groups/{id}/invites", new { })).Expect(BadRequest);
        Assert.Equal("AlreadyMember", (await owner.Post($"/api/groups/{id}/invites", new { username = owner.Username })).Expect(Conflict).Code);

        var invite = (await owner.Post($"/api/groups/{id}/invites", new { username = invitee.Username })).Expect(Created);
        Assert.Equal("Pending", invite.S("status"));
        Assert.Equal(owner.Username, invite["invitedBy"].S("username"));
        Assert.Equal("AlreadyInvited", (await owner.Post($"/api/groups/{id}/invites", new { username = invitee.Username })).Expect(Conflict).Code);
        Assert.Single((await owner.Get($"/api/groups/{id}/invites")).Expect(OK).Array);

        // The invitee is notified, sees the invite and a preview of the group, but not the group itself yet.
        var notified = Assert.Single(await Notifications(invitee, "GroupInvite"));
        Assert.Equal(id, notified.S("groupId"));
        Assert.Equal("The Table", notified.S("groupName"));
        Assert.Equal(owner.Username, notified["actor"].S("username"));
        var mine = Assert.Single((await invitee.Get("/api/users/me/group-invites")).Expect(OK).Array);
        Assert.Equal("The Table", mine!["group"].S("name"));
        Assert.Equal(1, mine["group"].I("memberCount"));
        (await invitee.Get($"/api/groups/{id}")).Expect(NotFound);
        (await other.Get($"/api/group-invites/{invite.Id}")).Expect(NotFound);
        (await other.Post($"/api/group-invites/{invite.Id}/accept")).Expect(NotFound);

        // Declining is final for that invite, and can be repeated.
        Assert.Equal("Declined", (await invitee.Post($"/api/group-invites/{invite.Id}/decline")).Expect(OK).S("status"));
        (await invitee.Post($"/api/group-invites/{invite.Id}/decline")).Expect(OK);
        Assert.Equal("InviteClosed", (await invitee.Post($"/api/group-invites/{invite.Id}/accept")).Expect(Conflict).Code);
        Assert.Empty((await invitee.Get("/api/users/me/group-invites")).Expect(OK).Array);

        // A canceled invite is closed and its notification goes away.
        var second = (await owner.Post($"/api/groups/{id}/invites", new { username = invitee.Username })).Expect(Created).Id;
        (await owner.Delete($"/api/groups/{id}/invites/{second}")).Expect(NoContent);
        Assert.Empty(await Notifications(invitee, "GroupInvite"));
        Assert.Equal("InviteClosed", (await invitee.Post($"/api/group-invites/{second}/accept")).Expect(Conflict).Code);
        Assert.Equal("Canceled", (await invitee.Get($"/api/group-invites/{second}")).Expect(OK).S("status"));

        // Accepting joins as a player with the default role; accepting again is fine.
        var third = (await owner.Post($"/api/groups/{id}/invites", new { username = invitee.Username })).Expect(Created).Id;
        var joined = (await invitee.Post($"/api/group-invites/{third}/accept")).Expect(OK);
        Assert.Equal("Player", joined["me"].S("role"));
        Assert.Equal(2, joined.Body.I("memberCount"));
        (await invitee.Post($"/api/group-invites/{third}/accept")).Expect(OK);
        Assert.Equal(new[] { owner.UserId, invitee.UserId },
            (await owner.Get($"/api/groups/{id}/members")).Expect(OK).Array.Select(m => m!["user"].S("id")).ToArray());

        // Players can't invite.
        Assert.Equal("NotGm", (await invitee.Post($"/api/groups/{id}/invites", new { username = other.Username })).Expect(Forbidden).Code);
        Assert.Equal("NotGm", (await invitee.Get($"/api/groups/{id}/invites")).Expect(Forbidden).Code);

        // Joining another way cancels a pending invite.
        var pending = (await owner.Post($"/api/groups/{id}/invites", new { username = other.Username })).Expect(Created).Id;
        await Join(owner, other, id);
        Assert.Equal("Canceled", (await other.Get($"/api/group-invites/{pending}")).Expect(OK).S("status"));
    }

    [Fact]
    public async Task Codes_work_for_anyone_until_they_expire_or_are_revoked()
    {
        var owner = await NewUser();
        var player = await NewUser();
        var friend = await NewUser();
        var latecomer = await NewUser();
        var id = await NewGroup(owner);

        var created = (await owner.Post($"/api/groups/{id}/invite-codes")).Expect(Created);
        var code = created.S("code")!;
        Assert.Equal(10, code.Length);
        Assert.Equal(owner.Username, created["createdBy"].S("username"));

        // Opening the link (or entering the code, in any case) shows the group; declining needs nothing.
        var preview = (await player.Get($"/api/invite-codes/{code.ToLowerInvariant()}")).Expect(OK);
        Assert.Equal("The Table", preview["group"].S("name"));
        Assert.False(preview["alreadyMember"].GetValue<bool>());
        (await player.Get("/api/invite-codes/NOTACODE00")).Expect(NotFound);
        (await player.Get("/api/invite-codes/bad!code")).Expect(NotFound);

        // One code, many people.
        (await player.Post($"/api/invite-codes/{code}/accept")).Expect(OK);
        (await friend.Post($"/api/invite-codes/{code}/accept")).Expect(OK);
        (await friend.Post($"/api/invite-codes/{code}/accept")).Expect(OK);
        Assert.True((await friend.Get($"/api/invite-codes/{code}")).Expect(OK)["alreadyMember"].GetValue<bool>());
        Assert.Equal(3, (await owner.Get($"/api/groups/{id}")).Expect(OK).Body.I("memberCount"));

        // Only GMs make, list and revoke codes.
        Assert.Equal("NotGm", (await player.Post($"/api/groups/{id}/invite-codes")).Expect(Forbidden).Code);
        Assert.Equal("NotGm", (await player.Get($"/api/groups/{id}/invite-codes")).Expect(Forbidden).Code);
        Assert.Equal("NotGm", (await player.Delete($"/api/groups/{id}/invite-codes/{created.Id}")).Expect(Forbidden).Code);

        var revoked = (await owner.Post($"/api/groups/{id}/invite-codes")).Expect(Created);
        Assert.Equal(2, (await owner.Get($"/api/groups/{id}/invite-codes")).Expect(OK).Array.Count);
        (await owner.Delete($"/api/groups/{id}/invite-codes/{revoked.Id}")).Expect(NoContent);
        (await latecomer.Post($"/api/invite-codes/{revoked.S("code")}/accept")).Expect(NotFound);

        // Codes expire after 24 hours.
        Factory.Clock.Advance(TimeSpan.FromHours(25));
        (await latecomer.Get($"/api/invite-codes/{code}")).Expect(NotFound);
        (await latecomer.Post($"/api/invite-codes/{code}/accept")).Expect(NotFound);
        Assert.Empty((await owner.Get($"/api/groups/{id}/invite-codes")).Expect(OK).Array);
    }

    [Fact]
    public async Task Kicked_members_need_a_new_invite_and_come_back_as_they_were()
    {
        var owner = await NewUser();
        var gm = await NewUser();
        var player = await NewUser();
        var id = await NewGroup(owner);
        await Join(owner, gm, id);
        await Join(owner, player, id);
        (await owner.Put($"/api/groups/{id}/members/{gm.UserId}/role", new { role = "Gm" })).Expect(OK);
        var role = (await gm.Post($"/api/groups/{id}/player-roles", new { name = "Rogues" })).Expect(Created).Id;
        (await gm.Put($"/api/groups/{id}/members/{player.UserId}/player-role", new { playerRoleId = role })).Expect(OK);

        var oldCode = (await gm.Post($"/api/groups/{id}/invite-codes")).Expect(Created).S("code");

        // Who can kick whom.
        Assert.Equal("NotGm", (await player.Delete($"/api/groups/{id}/members/{gm.UserId}")).Expect(Forbidden).Code);
        Assert.Equal("CantKickOwner", (await gm.Delete($"/api/groups/{id}/members/{owner.UserId}")).Expect(Conflict).Code);
        (await gm.Delete($"/api/groups/{id}/members/{gm.UserId}")).Expect(BadRequest);

        (await gm.Delete($"/api/groups/{id}/members/{player.UserId}")).Expect(NoContent);
        var kicked = Assert.Single(await Notifications(player, "GroupKicked"));
        Assert.Equal("The Table", kicked.S("groupName"));
        (await player.Get($"/api/groups/{id}")).Expect(NotFound);
        Assert.Empty((await player.Get("/api/groups")).Expect(OK).Array);
        Assert.Equal(2, (await owner.Get($"/api/groups/{id}/members")).Expect(OK).Array.Count);

        // Codes and invites from before the kick don't work for them.
        Assert.Equal("KickedSinceInvite", (await player.Get($"/api/invite-codes/{oldCode}")).Expect(Conflict).Code);
        Assert.Equal("KickedSinceInvite", (await player.Post($"/api/invite-codes/{oldCode}/accept")).Expect(Conflict).Code);

        // A new invite works, and they come back with the player role they had.
        var invite = (await gm.Post($"/api/groups/{id}/invites", new { username = player.Username })).Expect(Created).Id;
        var back = (await player.Post($"/api/group-invites/{invite}/accept")).Expect(OK);
        Assert.Equal("Rogues", back["me"]["playerRole"].S("name"));

        // Only the owner kicks GMs; a kicked GM comes back as a player.
        var otherGm = await NewUser();
        await Join(owner, otherGm, id);
        (await owner.Put($"/api/groups/{id}/members/{otherGm.UserId}/role", new { role = "Gm" })).Expect(OK);
        Assert.Equal("NotOwner", (await gm.Delete($"/api/groups/{id}/members/{otherGm.UserId}")).Expect(Forbidden).Code);
        (await owner.Delete($"/api/groups/{id}/members/{gm.UserId}")).Expect(NoContent);
        await Join(owner, gm, id);
        Assert.Equal("Player", (await Member(owner, id, gm.UserId)).S("role"));

        // Leaving: anyone but the owner. Leaving doesn't block old codes.
        Assert.Equal("OwnerCantLeave", (await owner.Delete($"/api/groups/{id}/members/me")).Expect(Conflict).Code);
        var code = (await owner.Post($"/api/groups/{id}/invite-codes")).Expect(Created).S("code");
        (await player.Delete($"/api/groups/{id}/members/me")).Expect(NoContent);
        (await player.Get($"/api/groups/{id}")).Expect(NotFound);
        (await player.Post($"/api/invite-codes/{code}/accept")).Expect(OK);
    }

    [Fact]
    public async Task The_owner_manages_gms_and_gms_manage_player_roles()
    {
        var owner = await NewUser();
        var gm = await NewUser();
        var player = await NewUser();
        var id = await NewGroup(owner);
        await Join(owner, gm, id);
        await Join(owner, player, id);

        // Only the owner changes Player/GM, and not for themself.
        Assert.Equal("NotOwner", (await player.Put($"/api/groups/{id}/members/{gm.UserId}/role", new { role = "Gm" })).Expect(Forbidden).Code);
        (await owner.Put($"/api/groups/{id}/members/{owner.UserId}/role", new { role = "Player" })).Expect(BadRequest);
        (await owner.Put($"/api/groups/{id}/members/{gm.UserId}/role", new { })).Expect(BadRequest);
        var promoted = (await owner.Put($"/api/groups/{id}/members/{gm.UserId}/role", new { role = "Gm" })).Expect(OK);
        Assert.Equal("Gm", promoted.S("role"));
        Assert.True(promoted.Body.IsNull("playerRole"));
        Assert.Single(await Notifications(gm, "GroupRoleChanged"));
        (await owner.Put($"/api/groups/{id}/members/{gm.UserId}/role", new { role = "Gm" })).Expect(OK);
        Assert.Single(await Notifications(gm, "GroupRoleChanged")); // no change, no notification
        Assert.Equal("NotOwner", (await gm.Put($"/api/groups/{id}/members/{player.UserId}/role", new { role = "Gm" })).Expect(Forbidden).Code);

        // Members are listed owner first, then GMs, then players.
        var members = (await player.Get($"/api/groups/{id}/members")).Expect(OK).Array;
        Assert.Equal(new[] { owner.UserId, gm.UserId, player.UserId }, members.Select(m => m!["user"].S("id")).ToArray());
        Assert.True(members[0]!["isOwner"]!.GetValue<bool>());

        // GMs make player roles; names are unique per group.
        Assert.Equal("NotGm", (await player.Post($"/api/groups/{id}/player-roles", new { name = "Mages" })).Expect(Forbidden).Code);
        (await gm.Post($"/api/groups/{id}/player-roles", new { name = "" })).Expect(BadRequest);
        var mages = (await gm.Post($"/api/groups/{id}/player-roles", new { name = "Mages" })).Expect(Created);
        Assert.False(mages["isDefault"].GetValue<bool>());
        Assert.Equal("NameConflict", (await gm.Post($"/api/groups/{id}/player-roles", new { name = "Mages" })).Expect(Conflict).Code);
        Assert.Equal("NameConflict", (await gm.Put($"/api/groups/{id}/player-roles/{mages.Id}", new { name = "Player" })).Expect(Conflict).Code);

        // Giving a player a role notifies them; GMs have no player role.
        var assigned = (await gm.Put($"/api/groups/{id}/members/{player.UserId}/player-role", new { playerRoleId = mages.Id })).Expect(OK);
        Assert.Equal("Mages", assigned["playerRole"].S("name"));
        Assert.Single(await Notifications(player, "GroupRoleChanged"));
        Assert.Equal("NotAPlayer", (await gm.Put($"/api/groups/{id}/members/{owner.UserId}/player-role", new { playerRoleId = mages.Id })).Expect(Conflict).Code);
        (await gm.Put($"/api/groups/{id}/members/{player.UserId}/player-role", new { playerRoleId = NewId() })).Expect(BadRequest);
        var roles = (await player.Get($"/api/groups/{id}/player-roles")).Expect(OK);
        Assert.Equal(new[] { "Player", "Mages" }, roles.Names);
        Assert.Equal(1, roles[1].I("playerCount"));

        // The default role can be renamed but not deleted; deleting another moves its players to the default.
        var defaultRole = roles[0]!.S("id");
        (await gm.Put($"/api/groups/{id}/player-roles/{defaultRole}", new { name = "Adventurer" })).Expect(OK);
        Assert.Equal("DefaultRole", (await gm.Delete($"/api/groups/{id}/player-roles/{defaultRole}")).Expect(Conflict).Code);
        (await gm.Delete($"/api/groups/{id}/player-roles/{mages.Id}")).Expect(NoContent);
        Assert.Equal("Adventurer", (await Member(owner, id, player.UserId))["playerRole"].S("name"));
        Assert.Equal(2, (await Notifications(player, "GroupRoleChanged")).Count);
        (await gm.Get($"/api/groups/{id}/player-roles/{mages.Id}")).Expect(NotFound);

        // A GM made a player again gets back their player role.
        (await owner.Put($"/api/groups/{id}/members/{gm.UserId}/role", new { role = "Player" })).Expect(OK);
        Assert.Equal("Adventurer", (await Member(owner, id, gm.UserId))["playerRole"].S("name"));
    }

    [Fact]
    public async Task Ownership_can_be_transferred()
    {
        var owner = await NewUser();
        var player = await NewUser();
        var stranger = await NewUser();
        var id = await NewGroup(owner);
        await Join(owner, player, id);

        Assert.Equal("NotOwner", (await player.Post($"/api/groups/{id}/transfer-ownership", new { userId = player.UserId })).Expect(Forbidden).Code);
        (await owner.Post($"/api/groups/{id}/transfer-ownership", new { userId = owner.UserId })).Expect(BadRequest);
        (await owner.Post($"/api/groups/{id}/transfer-ownership", new { userId = stranger.UserId })).Expect(BadRequest);
        (await owner.Post($"/api/groups/{id}/transfer-ownership", new { })).Expect(BadRequest);

        var after = (await owner.Post($"/api/groups/{id}/transfer-ownership", new { userId = player.UserId })).Expect(OK);
        Assert.Equal("Player", after["me"].S("role"));
        Assert.False(after["me"]["isOwner"]!.GetValue<bool>());
        Assert.Equal(player.Username, after["owner"].S("username"));
        Assert.Equal("Player", after["me"]["playerRole"].S("name"));

        var newOwner = (await player.Get($"/api/groups/{id}")).Expect(OK);
        Assert.Equal("Gm", newOwner["me"].S("role"));
        Assert.True(newOwner["me"]["isOwner"]!.GetValue<bool>());
        Assert.Single(await Notifications(player, "GroupOwnershipTransferred"));

        // The old owner can now leave; the new one can't.
        Assert.Equal("OwnerCantLeave", (await player.Delete($"/api/groups/{id}/members/me")).Expect(Conflict).Code);
        (await owner.Delete($"/api/groups/{id}/members/me")).Expect(NoContent);
    }

    [Fact]
    public async Task Deleting_the_owners_account_hands_the_group_to_the_first_gm_or_orphans_it()
    {
        // With GMs: the one appointed longest ago inherits it.
        var owner = await NewUser();
        var firstGm = await NewUser();
        var secondGm = await NewUser();
        var id = await NewGroup(owner);
        await Join(owner, secondGm, id);
        await Join(owner, firstGm, id);
        (await owner.Put($"/api/groups/{id}/members/{firstGm.UserId}/role", new { role = "Gm" })).Expect(OK);
        (await owner.Put($"/api/groups/{id}/members/{secondGm.UserId}/role", new { role = "Gm" })).Expect(OK);
        (await owner.Delete("/api/users/me", new { password = ApiClient.Password })).Expect(NoContent);

        var inherited = (await firstGm.Get($"/api/groups/{id}")).Expect(OK);
        Assert.True(inherited["me"]["isOwner"]!.GetValue<bool>());
        Assert.False(inherited["isOrphaned"].GetValue<bool>());
        Assert.Equal(2, inherited.Body.I("memberCount"));
        var notified = Assert.Single(await Notifications(firstGm, "GroupOwnershipTransferred"));
        Assert.True(notified.IsNull("actor"));
        Assert.Empty(await Notifications(secondGm, "GroupOwnershipTransferred"));

        // Without another GM: orphaned. It keeps working, but nobody can do owner things.
        var lonelyOwner = await NewUser();
        var player = await NewUser();
        var otherPlayer = await NewUser();
        var orphan = await NewGroup(lonelyOwner, "Orphan Table");
        await Join(lonelyOwner, player, orphan);
        var code = (await lonelyOwner.Post($"/api/groups/{orphan}/invite-codes")).Expect(Created).S("code");
        (await lonelyOwner.Delete("/api/users/me", new { password = ApiClient.Password })).Expect(NoContent);

        var view = (await player.Get($"/api/groups/{orphan}")).Expect(OK);
        Assert.True(view["isOrphaned"].GetValue<bool>());
        Assert.True(view.Body.IsNull("owner"));
        Assert.NotNull(view.S("orphanedAt"));
        var preview = (await otherPlayer.Get($"/api/invite-codes/{code}")).Expect(OK);
        Assert.True(preview["group"]["isOrphaned"]!.GetValue<bool>());
        (await otherPlayer.Post($"/api/invite-codes/{code}/accept")).Expect(OK);
        Assert.Equal("NotOwner", (await player.Delete($"/api/groups/{orphan}")).Expect(Forbidden).Code);

        // Once the last member leaves an orphaned group, it's deleted.
        (await player.Delete($"/api/groups/{orphan}/members/me")).Expect(NoContent);
        await using (var db = Factory.CreateDbContext())
        {
            Assert.True(await db.Groups.AnyAsync(g => g.Id == Guid.Parse(orphan)));
        }

        (await otherPlayer.Delete("/api/users/me", new { password = ApiClient.Password })).Expect(NoContent);
        await using (var db = Factory.CreateDbContext())
        {
            Assert.False(await db.Groups.AnyAsync(g => g.Id == Guid.Parse(orphan)));
        }
    }
}
