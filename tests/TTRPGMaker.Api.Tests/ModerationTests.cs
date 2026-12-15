using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Tests.Infrastructure;
using Xunit;
using static System.Net.HttpStatusCode;

namespace TTRPGMaker.Api.Tests;

public class ModerationTests : ApiTest
{
    public ModerationTests(ApiFactory factory) : base(factory)
    {
    }

    /// <summary>A new user made admin directly in the database (the API has no way to).</summary>
    private async Task<ApiClient> NewAdmin()
    {
        var admin = await NewUser();
        await using var db = Factory.CreateDbContext();
        await db.Users.Where(u => u.Id == Guid.Parse(admin.UserId)).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true));
        return admin;
    }

    /// <summary>Publishes a fresh library ability of the user's and returns the posting id.</summary>
    private static async Task<string> Posting(ApiClient api, string? description = "A listing", bool publish = true)
    {
        var ability = (await api.Post("/api/abilities", new { name = $"Ability {Guid.NewGuid():N}", description = (string?)null })).Expect(Created);
        var query = publish ? "?publish=true" : "";
        return (await api.Post("/api/postings" + query, new { kind = "Ability", sourceId = ability.Id, description })).Expect(Created).Id;
    }

    private static async Task<string> Comment(ApiClient api, string postingId, string body = "Nice") =>
        (await api.Post($"/api/postings/{postingId}/comments", new { body })).Expect(Created).Id;

    private static Task<ApiResponse> Report(ApiClient api, string postingId, string reason = "Spam", string? details = null) =>
        api.Post($"/api/postings/{postingId}/reports", new { reason, details });

    private static Task<ApiResponse> ReportComment(ApiClient api, string commentId, string reason = "Harassment", string? details = null) =>
        api.Post($"/api/comments/{commentId}/reports", new { reason, details });

    /// <summary>The user's notifications of one type, newest first.</summary>
    private static async Task<List<JsonNode>> Notifications(ApiClient api, string type) =>
        (await api.Get("/api/notifications")).Expect(OK).Array
            .Where(n => n.S("type") == type)
            .Select(n => n!)
            .ToList();

    private static List<string?> Timeline(ApiResponse item) => item.Body.A("timeline").Select(e => e.S("type")).ToList();

    [Fact]
    public async Task Reports_follow_the_rules_and_only_admins_see_the_queue()
    {
        var publisher = await NewUser();
        var reporter = await NewUser();
        var posting = await Posting(publisher);
        var draft = await Posting(publisher, publish: false);
        var comment = await Comment(publisher, posting);

        // Not your own, not drafts, Other needs details, details have a limit.
        (await Report(publisher, posting)).Expect(BadRequest);
        (await ReportComment(publisher, comment)).Expect(BadRequest);
        (await Report(reporter, draft)).Expect(NotFound);
        (await Report(reporter, posting, "Other")).Expect(BadRequest);
        (await Report(reporter, posting, "Other", new string('x', 1001))).Expect(BadRequest);
        (await reporter.Post($"/api/postings/{posting}/reports", new { details = "no reason" })).Expect(BadRequest);

        var report = (await Report(reporter, posting, "Other", "  Looks copied  ")).Expect(Created);
        Assert.Equal("Looks copied", report.S("details"));
        Assert.Equal("Open", report.S("status"));
        Assert.Equal("AlreadyReported", (await Report(reporter, posting)).Expect(Conflict).Code);

        // Withdrawing while open allows a new report.
        (await reporter.Delete($"/api/reports/{report.Id}")).Expect(NoContent);
        (await publisher.Delete($"/api/reports/{report.Id}")).Expect(NotFound);
        var again = (await Report(reporter, posting, "StolenContent")).Expect(Created).Id;
        var onComment = (await ReportComment(reporter, comment, "Username")).Expect(Created).Id;
        var mine = (await reporter.Get("/api/users/me/reports")).Expect(OK).Array;
        Assert.Equal(new[] { onComment, again }, mine.Select(r => r.S("id")));

        // Only admins moderate.
        Assert.Equal("NotAdmin", (await reporter.Get("/api/admin/queue")).Expect(Forbidden).Code);
        (await Factory.NewClient().Get("/api/admin/queue")).Expect(Unauthorized);

        // Once resolved, the report can't be withdrawn and the item can't be reported again by them.
        var admin = await NewAdmin();
        (await admin.Post($"/api/admin/postings/{posting}/resolve", new { })).Expect(OK);
        Assert.Equal("ReportResolved", (await reporter.Delete($"/api/reports/{again}")).Expect(Conflict).Code);
        Assert.Equal("AlreadyReported", (await Report(reporter, posting)).Expect(Conflict).Code);
        Assert.Equal("Dismissed", (await reporter.Get("/api/users/me/reports")).Expect(OK).Array.First(r => r.S("id") == again).S("status"));
        Assert.Single(await Notifications(reporter, "ReportDismissed"));

        // Nothing left to dismiss.
        Assert.Equal("NothingToResolve", (await admin.Post($"/api/admin/postings/{posting}/resolve", new { })).Expect(Conflict).Code);

        // Admins can report like anyone.
        (await Report(admin, posting)).Expect(Created);
    }

    [Fact]
    public async Task The_queue_groups_reports_by_item_with_the_most_reported_first()
    {
        var publisher = await NewUser();
        var a = await NewUser();
        var b = await NewUser();
        var admin = await NewAdmin();
        var once = await Posting(publisher);
        var twice = await Posting(publisher);
        var comment = await Comment(publisher, twice, "rude words");

        (await Report(a, once)).Expect(Created);
        (await Report(a, twice, "Spam")).Expect(Created);
        (await Report(b, twice, "Harassment")).Expect(Created);
        (await ReportComment(a, comment)).Expect(Created);

        var items = (await admin.Get("/api/admin/queue?pageSize=100")).Expect(OK).Body.A("items")
            .Where(i => i.S("postingId") == once || i.S("postingId") == twice)
            .ToList();
        Assert.Equal(3, items.Count);
        var first = items[0];
        Assert.Equal(twice, first.S("postingId"));
        Assert.True(first.IsNull("commentId"));
        Assert.Equal(2, first.I("openReports"));
        Assert.Equal(2, first.A("reasons").Count);
        Assert.Equal(publisher.Username, first!["owner"].S("username"));
        var commentItem = items.Single(i => i.S("commentId") == comment);
        Assert.Equal("rude words", commentItem.S("commentBody"));
        Assert.Equal("Harassment", commentItem.A("reasons")[0].S("reason"));

        // Resolving removes the item from the queue.
        (await admin.Post($"/api/admin/postings/{twice}/resolve", new { })).Expect(OK);
        var left = (await admin.Get("/api/admin/queue?pageSize=100")).Expect(OK).Body.A("items")
            .Where(i => i.S("postingId") == twice).ToList();
        Assert.Equal(comment, Assert.Single(left).S("commentId"));
    }

    [Fact]
    public async Task Removed_postings_are_hidden_appealable_and_restorable()
    {
        var publisher = await NewUser();
        var reporter = await NewUser();
        var other = await NewUser();
        var admin = await NewAdmin();
        var posting = await Posting(publisher, "Bad listing");
        await Comment(other, posting);
        (await Report(reporter, posting, "HatefulOrExplicit", "Offensive")).Expect(Created);

        var resolved = (await admin.Post($"/api/admin/postings/{posting}/resolve", new { remove = true, note = "Hateful content" })).Expect(OK);
        Assert.Equal("Removed", resolved.S("postingStatus"));
        Assert.NotNull(resolved["latestVersion"]["content"]); // admins still see it

        // Hidden from everyone else: no browse, description, content, comments, likes or downloads.
        var anon = Factory.NewClient();
        var view = (await anon.Get($"/api/postings/{posting}")).Expect(OK);
        Assert.Equal("Removed", view.S("status"));
        Assert.True(view.Body.IsNull("description"));
        Assert.True(view.Body.IsNull("removalNote"));
        Assert.True((await anon.Get($"/api/postings/{posting}/versions/1")).Expect(OK).Body.IsNull("content"));
        Assert.Empty((await anon.Get($"/api/postings/{posting}/comments")).Expect(OK).Body.A("items"));
        Assert.DoesNotContain(posting, (await anon.Get("/api/postings?kind=Ability&pageSize=100&sort=Published")).Expect(OK).Body.A("items").Select(i => i.S("id")));
        // Its name is hidden too, wherever it appears, since it could be what got it reported.
        var name = (await publisher.Get($"/api/postings/{posting}")).Expect(OK).S("name");
        Assert.NotNull(name);
        Assert.Equal(name, resolved.S("postingName"));
        Assert.True(view.Body.IsNull("name"));
        Assert.True((await other.Get($"/api/postings/{posting}")).Expect(OK).Body.IsNull("name"));
        Assert.True(view["latestVersion"].IsNull("name"));
        Assert.True((await anon.Get($"/api/postings/{posting}/versions")).Expect(OK).Array[0].IsNull("name"));
        Assert.True((await anon.Get($"/api/postings/{posting}/versions/1")).Expect(OK).Body.IsNull("name"));
        Assert.True((await anon.Get($"/api/postings/{posting}/credits")).Expect(OK).Body.A("users")[0].A("credits")[0].IsNull("postingName"));
        Assert.True(Assert.Single((await reporter.Get("/api/users/me/reports")).Expect(OK).Array).IsNull("postingName"));
        Assert.True(Assert.Single(await Notifications(reporter, "ReportActionTaken")).IsNull("postingName"));
        Assert.Equal(name, Assert.Single(await Notifications(publisher, "PostingRemoved")).S("postingName"));
        Assert.Equal(name, (await publisher.Get($"/api/postings/{posting}/versions/1")).Expect(OK).S("name"));
        Assert.Equal(name, (await publisher.Get($"/api/postings/{posting}/credits")).Expect(OK).Body.A("users")[0].A("credits")[0].S("postingName"));

        (await other.Put($"/api/postings/{posting}/like", null)).Expect(NotFound);
        (await other.Post($"/api/postings/{posting}/download", new { })).Expect(NotFound);
        Assert.Equal("NotReportable", (await Report(other, posting)).Expect(Conflict).Code);

        // The publisher sees it, with the reason, but can't change it.
        var own = (await publisher.Get($"/api/postings/{posting}")).Expect(OK);
        Assert.Equal("Hateful content", own.S("removalNote"));
        Assert.Equal("Bad listing", own.S("description"));
        Assert.NotNull((await publisher.Get($"/api/postings/{posting}/versions/1")).Expect(OK)["content"]);
        var listed = (await publisher.Get("/api/users/me/postings?status=Removed")).Expect(OK).Body.A("items");
        Assert.Equal("Hateful content", Assert.Single(listed).S("removalNote"));
        Assert.Equal("PostingRemoved", (await publisher.Patch($"/api/postings/{posting}", new { description = "x" })).Expect(Conflict).Code);
        Assert.Equal("Hateful content", Assert.Single(await Notifications(publisher, "PostingRemoved")).S("note"));
        Assert.Single(await Notifications(reporter, "ReportActionTaken"));

        // Appeal: only the publisher, once; a denial is final.
        (await other.Post($"/api/postings/{posting}/appeal", new { text = "Please" })).Expect(NotFound);
        (await publisher.Post($"/api/postings/{posting}/appeal", new { text = "  " })).Expect(BadRequest);
        var appeal = (await publisher.Post($"/api/postings/{posting}/appeal", new { text = "It was a joke" })).Expect(Created).Id;
        Assert.Equal("AlreadyAppealed", (await publisher.Post($"/api/postings/{posting}/appeal", new { text = "Again" })).Expect(Conflict).Code);
        Assert.Contains(appeal, (await admin.Get("/api/admin/appeals?pageSize=100")).Expect(OK).Body.A("items").Select(i => i.S("id")));
        var detail = (await admin.Get($"/api/admin/appeals/{appeal}")).Expect(OK);
        Assert.Equal(posting, detail["item"].S("postingId"));
        (await admin.Post($"/api/admin/appeals/{appeal}/deny", new { note = "No" })).Expect(OK);
        Assert.Equal("AppealDecided", (await admin.Post($"/api/admin/appeals/{appeal}/approve", new { })).Expect(Conflict).Code);
        Assert.Equal("No", Assert.Single(await Notifications(publisher, "AppealDenied")).S("note"));
        Assert.Equal("Denied", Assert.Single((await publisher.Get("/api/users/me/appeals")).Expect(OK).Array).S("status"));
        Assert.Equal("AlreadyAppealed", (await publisher.Post($"/api/postings/{posting}/appeal", new { text = "Again" })).Expect(Conflict).Code);

        // Admins can restore it anyway.
        (await admin.Post($"/api/admin/postings/{posting}/restore", new { note = "Second look" })).Expect(OK);
        Assert.Equal("NotRemoved", (await admin.Post($"/api/admin/postings/{posting}/restore", new { })).Expect(Conflict).Code);
        Assert.Equal("Active", (await anon.Get($"/api/postings/{posting}")).Expect(OK).S("status"));
        Assert.Single((await anon.Get($"/api/postings/{posting}/comments")).Expect(OK).Body.A("items"));
        Assert.Equal(name, (await anon.Get($"/api/postings/{posting}")).Expect(OK).S("name"));
        Assert.Single(await Notifications(publisher, "PostingRestored"));

        // A new removal can be appealed again, and approving restores it.
        (await Report(other, posting)).Expect(Created);
        (await admin.Post($"/api/admin/postings/{posting}/resolve", new { remove = true })).Expect(OK);
        var second = (await publisher.Post($"/api/postings/{posting}/appeal", new { text = "Please" })).Expect(Created).Id;
        var approved = (await admin.Post($"/api/admin/appeals/{second}/approve", new { note = "Fair" })).Expect(OK);
        Assert.Equal("Approved", approved["appeal"].S("status"));
        Assert.Equal("Active", (await anon.Get($"/api/postings/{posting}")).Expect(OK).S("status"));
        Assert.Single(await Notifications(publisher, "AppealApproved"));
        Assert.Single(await Notifications(publisher, "PostingRestored")); // only the admin's earlier restore

        // The whole history is on the item.
        var item = (await admin.Get($"/api/admin/postings/{posting}")).Expect(OK);
        Assert.Equal(
            new[] { "Reported", "Removed", "AppealFiled", "AppealDenied", "Restored", "Reported", "Removed", "AppealFiled", "Restored", "AppealApproved" },
            Timeline(item));
    }

    [Fact]
    public async Task Deleting_a_removed_posting_withdraws_its_appeal_and_keeps_it_for_moderators()
    {
        var publisher = await NewUser();
        var reporter = await NewUser();
        var admin = await NewAdmin();
        var posting = await Posting(publisher);
        (await Report(reporter, posting)).Expect(Created);
        (await admin.Post($"/api/admin/postings/{posting}/resolve", new { remove = true })).Expect(OK);
        (await publisher.Post($"/api/postings/{posting}/appeal", new { text = "Please" })).Expect(Created);

        (await publisher.Delete($"/api/postings/{posting}")).Expect(NoContent);
        Assert.Equal("Withdrawn", Assert.Single((await publisher.Get("/api/users/me/appeals")).Expect(OK).Array).S("status"));
        Assert.Equal("Deleted", (await Factory.NewClient().Get($"/api/postings/{posting}")).Expect(OK).S("status"));
        Assert.True((await publisher.Get($"/api/postings/{posting}/versions/1")).Expect(OK).Body.IsNull("content"));

        var item = (await admin.Get($"/api/admin/postings/{posting}")).Expect(OK);
        Assert.NotNull(item["latestVersion"]["content"]);
        Assert.Contains("AppealWithdrawn", Timeline(item));

        // An unreported posting's content is still wiped on delete.
        var plain = await Posting(publisher);
        (await publisher.Delete($"/api/postings/{plain}")).Expect(NoContent);
        Assert.True((await admin.Get($"/api/admin/postings/{plain}")).Expect(OK).Body!["latestVersion"]!.IsNull("content"));
    }

    [Fact]
    public async Task Removed_comments_show_as_removed_and_can_be_appealed()
    {
        var publisher = await NewUser();
        var author = await NewUser();
        var reporter = await NewUser();
        var admin = await NewAdmin();
        var posting = await Posting(publisher);
        var comment = await Comment(author, posting, "Mean words");
        var reply = await Comment(reporter, posting, "Other");
        (await ReportComment(reporter, comment)).Expect(Created);

        (await admin.Post($"/api/admin/comments/{comment}/resolve", new { remove = true, note = "Be kind" })).Expect(OK);

        var anon = Factory.NewClient();
        var seen = (await anon.Get($"/api/comments/{comment}")).Expect(OK);
        Assert.True(seen.Body!["isRemoved"]!.GetValue<bool>());
        Assert.True(seen.Body.IsNull("body"));
        Assert.True(seen.Body.IsNull("author"));
        var own = (await author.Get($"/api/comments/{comment}")).Expect(OK);
        Assert.Equal("Mean words", own.S("body"));
        Assert.Equal("Be kind", own.S("removalNote"));
        Assert.Equal(1, (await anon.Get($"/api/postings/{posting}")).Expect(OK).Body.I("commentCount"));

        Assert.Equal("CommentRemoved", (await reporter.Put($"/api/comments/{comment}/like", null)).Expect(Conflict).Code);
        Assert.Equal("CommentRemoved", (await reporter.Post($"/api/comments/{comment}/replies", new { body = "x" })).Expect(Conflict).Code);
        Assert.Equal("CommentRemoved", (await author.Put($"/api/comments/{comment}", new { body = "Sorry" })).Expect(Conflict).Code);
        Assert.Equal("NotReportable", (await ReportComment(publisher, comment)).Expect(Conflict).Code);
        Assert.Equal("Be kind", Assert.Single(await Notifications(author, "CommentRemoved")).S("note"));

        // Appeal approved: it's back and counted again.
        (await reporter.Post($"/api/comments/{comment}/appeal", new { text = "x" })).Expect(NotFound);
        var appeal = (await author.Post($"/api/comments/{comment}/appeal", new { text = "Context matters" })).Expect(Created).Id;
        (await admin.Post($"/api/admin/appeals/{appeal}/approve", new { })).Expect(OK);
        Assert.False((await anon.Get($"/api/comments/{comment}")).Expect(OK).Body!["isRemoved"]!.GetValue<bool>());
        Assert.Equal(2, (await anon.Get($"/api/postings/{posting}")).Expect(OK).Body.I("commentCount"));

        // Removed again, then deleted by its author: counted off only once.
        (await ReportComment(publisher, comment)).Expect(Created);
        (await admin.Post($"/api/admin/comments/{comment}/resolve", new { remove = true })).Expect(OK);
        (await author.Delete($"/api/comments/{comment}")).Expect(NoContent);
        Assert.Equal(1, (await anon.Get($"/api/postings/{posting}")).Expect(OK).Body.I("commentCount"));

        // Its history survives the delete.
        var item = (await admin.Get($"/api/admin/comments/{comment}")).Expect(OK);
        Assert.False(item.Body!["commentExists"]!.GetValue<bool>());
        Assert.Equal("Mean words", item.S("commentBody"));
        Assert.Equal(new[] { "Reported", "Removed", "AppealFiled", "Restored", "AppealApproved", "Reported", "Removed" }, Timeline(item));
        Assert.NotNull(reply);
    }

    [Fact]
    public async Task Week_suspensions_block_posting_commenting_and_reporting_until_they_end()
    {
        var user = await NewUser();
        var other = await NewUser();
        var admin = await NewAdmin();
        var posting = await Posting(user);
        var theirs = await Posting(other);
        var comment = await Comment(user, theirs);
        (await Report(other, posting)).Expect(Created);

        (await admin.Post($"/api/admin/postings/{posting}/resolve", new { suspend = "Week", note = "Cool off" })).Expect(OK);
        var suspensions = (await user.Get("/api/users/me/suspensions")).Expect(OK).Array;
        var suspension = Assert.Single(suspensions);
        Assert.True(suspension!["isActive"]!.GetValue<bool>());
        Assert.Equal("Cool off", Assert.Single(await Notifications(user, "AccountSuspended")).S("note"));
        Assert.Single(await Notifications(other, "ReportActionTaken"));

        // Content stays up.
        Assert.Equal("Active", (await other.Get($"/api/postings/{posting}")).Expect(OK).S("status"));

        // Blocked.
        var ability = (await user.Post("/api/abilities", new { name = "New", description = (string?)null })).Expect(Created).Id;
        Assert.Equal("Suspended", (await user.Post("/api/postings", new { kind = "Ability", sourceId = ability })).Expect(Forbidden).Code);
        Assert.Equal("Suspended", (await user.Patch($"/api/postings/{posting}", new { description = "x" })).Expect(Forbidden).Code);
        Assert.Equal("Suspended", (await user.Post($"/api/postings/{theirs}/comments", new { body = "x" })).Expect(Forbidden).Code);
        Assert.Equal("Suspended", (await user.Put($"/api/comments/{comment}", new { body = "x" })).Expect(Forbidden).Code);
        Assert.Equal("Suspended", (await Report(user, theirs)).Expect(Forbidden).Code);
        var otherAbility = (await other.Post("/api/abilities", new { name = "Shared", description = (string?)null })).Expect(Created).Id;
        (await other.Post("/api/postings", new { kind = "Ability", sourceId = otherAbility, collaborators = new[] { user.Username } })).Expect(BadRequest);

        // Still allowed.
        (await user.Put($"/api/postings/{theirs}/like", null)).Expect(OK);
        (await user.Post($"/api/postings/{theirs}/download", new { })).Expect(Created);
        (await user.Put("/api/users/me/username", new { username = user.Username + "x" })).Expect(OK);
        (await user.Delete($"/api/comments/{comment}")).Expect(NoContent);

        // A second suspension needs the first to end (a permanent one may replace it); admins can't be suspended.
        Assert.Equal("CantSuspend", (await admin.Post($"/api/admin/users/{user.UserId}/suspensions", new { kind = "Week" })).Expect(Conflict).Code);
        var otherAdmin = await NewAdmin();
        Assert.Equal("CantSuspend", (await admin.Post($"/api/admin/users/{otherAdmin.UserId}/suspensions", new { kind = "Week" })).Expect(Conflict).Code);

        // A week later it's over.
        Factory.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        (await user.Post("/api/postings", new { kind = "Ability", sourceId = ability })).Expect(Created);
        Assert.False(Assert.Single((await user.Get("/api/users/me/suspensions")).Expect(OK).Array)!["isActive"]!.GetValue<bool>());
        Assert.Equal("NotAppealable", (await user.Post($"/api/suspensions/{suspension.S("id")}/appeal", new { text = "x" })).Expect(Conflict).Code);
    }

    [Fact]
    public async Task Permanent_suspensions_remove_everything_and_lifting_brings_back_what_they_removed()
    {
        var user = await NewUser();
        var other = await NewUser();
        var admin = await NewAdmin();
        var kept = await Posting(user);
        var individually = await Posting(user);
        var reported = await Posting(user);
        var theirs = await Posting(other);
        var comment = await Comment(user, theirs);
        (await Report(other, individually)).Expect(Created);
        (await admin.Post($"/api/admin/postings/{individually}/resolve", new { remove = true })).Expect(OK);
        (await Report(other, reported)).Expect(Created);

        // The suspension: from the report, also removing the reported posting itself.
        (await admin.Post($"/api/admin/postings/{reported}/resolve", new { remove = true, suspend = "Permanent", note = "Repeated abuse" })).Expect(OK);
        var anon = Factory.NewClient();
        foreach (var id in new[] { kept, individually, reported })
        {
            Assert.Equal("Removed", (await anon.Get($"/api/postings/{id}")).Expect(OK).S("status"));
        }

        Assert.True((await anon.Get($"/api/comments/{comment}")).Expect(OK).Body!["isRemoved"]!.GetValue<bool>());
        Assert.Equal(0, (await anon.Get($"/api/postings/{theirs}")).Expect(OK).Body.I("commentCount"));

        // A posting removed only by the suspension has no appeal of its own; the suspension has one.
        Assert.Equal("NotAppealable", (await user.Post($"/api/postings/{kept}/appeal", new { text = "x" })).Expect(Conflict).Code);
        var suspensionId = Assert.Single((await user.Get("/api/users/me/suspensions")).Expect(OK).Array).S("id");
        var appeal = (await user.Post($"/api/suspensions/{suspensionId}/appeal", new { text = "I've changed" })).Expect(Created).Id;
        Assert.Equal("AlreadyAppealed", (await user.Post($"/api/suspensions/{suspensionId}/appeal", new { text = "Again" })).Expect(Conflict).Code);
        Assert.Equal("CantSuspend", (await admin.Post($"/api/admin/users/{user.UserId}/suspensions", new { kind = "Week" })).Expect(Conflict).Code);

        // The admin sees the user's whole standing on the appeal.
        var detail = (await admin.Get($"/api/admin/appeals/{appeal}")).Expect(OK);
        Assert.Equal(2, detail["user"].A("reports").Count);
        Assert.Equal("Permanent", detail["user"]["activeSuspension"].S("kind"));

        // Approved: the suspension is lifted, and only what it removed comes back.
        (await admin.Post($"/api/admin/appeals/{appeal}/approve", new { note = "Second chance" })).Expect(OK);
        Assert.Equal("Active", (await anon.Get($"/api/postings/{kept}")).Expect(OK).S("status"));
        Assert.Equal("Removed", (await anon.Get($"/api/postings/{individually}")).Expect(OK).S("status"));
        Assert.Equal("Removed", (await anon.Get($"/api/postings/{reported}")).Expect(OK).S("status"));
        Assert.False((await anon.Get($"/api/comments/{comment}")).Expect(OK).Body!["isRemoved"]!.GetValue<bool>());
        Assert.Equal(1, (await anon.Get($"/api/postings/{theirs}")).Expect(OK).Body.I("commentCount"));
        Assert.Single(await Notifications(user, "AppealApproved"));
        Assert.Empty(await Notifications(user, "SuspensionLifted"));
        (await user.Post($"/api/postings/{theirs}/comments", new { body = "Back" })).Expect(Created);

        // The reported posting was removed in its own right, so it can be appealed.
        (await user.Post($"/api/postings/{reported}/appeal", new { text = "x" })).Expect(Created);

        // Suspending by hand and lifting by hand work the same way.
        (await admin.Post($"/api/admin/users/{user.UserId}/suspensions", new { kind = "Permanent" })).Expect(Created);
        Assert.Equal("Removed", (await anon.Get($"/api/postings/{kept}")).Expect(OK).S("status"));
        var standing = (await admin.Get($"/api/admin/users/{user.UserId}")).Expect(OK);
        var active = standing["activeSuspension"].S("id");
        (await admin.Post($"/api/admin/suspensions/{active}/lift", new { })).Expect(OK);
        Assert.Equal("NotActive", (await admin.Post($"/api/admin/suspensions/{active}/lift", new { })).Expect(Conflict).Code);
        Assert.Equal("Active", (await anon.Get($"/api/postings/{kept}")).Expect(OK).S("status"));
        Assert.Single(await Notifications(user, "SuspensionLifted"));
    }

    [Fact]
    public async Task Usernames_can_be_changed_and_reset_by_admins()
    {
        var user = await NewUser();
        var other = await NewUser();
        var admin = await NewAdmin();

        (await user.Put("/api/users/me/username", new { username = other.Username })).Expect(Conflict);
        (await user.Put("/api/users/me/username", new { username = " " })).Expect(BadRequest);
        (await user.Put("/api/users/me/username", new { username = new string('a', 33) })).Expect(BadRequest);
        var renamed = "R" + Guid.NewGuid().ToString("N")[..10];
        Assert.Equal(renamed, (await user.Put("/api/users/me/username", new { username = renamed })).Expect(OK).S("username"));

        // Reset from a username report.
        var comment = await Comment(user, await Posting(other));
        (await ReportComment(other, comment, "Username")).Expect(Created);
        (await admin.Post($"/api/admin/comments/{comment}/resolve", new { resetUsername = true, note = "Pick another" })).Expect(OK);
        var reset = (await user.Get($"/api/comments/{comment}")).Expect(OK)["author"].S("username");
        Assert.Matches("^user-[0-9a-f]{8}$", reset!);
        Assert.Equal("Pick another", Assert.Single(await Notifications(user, "UsernameReset")).S("note"));
        Assert.Single(await Notifications(other, "ReportActionTaken"));

        var history = (await admin.Get($"/api/admin/users/{user.UserId}")).Expect(OK).Body.A("history");
        var entry = Assert.Single(history);
        Assert.Equal("UsernameReset", entry.S("type"));
        Assert.Equal($"{renamed} -> {reset}", entry.S("details"));

        // The report kept the name as it was.
        var item = (await admin.Get($"/api/admin/comments/{comment}")).Expect(OK);
        Assert.Equal(new[] { "Reported", "UsernameReset" }, Timeline(item));

        // Resetting directly, and they can pick a new one afterwards.
        (await admin.Post($"/api/admin/users/{user.UserId}/reset-username", new { })).Expect(OK);
        (await user.Put("/api/users/me/username", new { username = renamed })).Expect(OK);
    }
}
