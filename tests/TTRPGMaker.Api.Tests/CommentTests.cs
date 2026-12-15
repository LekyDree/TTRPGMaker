using System.Text.Json.Nodes;
using TTRPGMaker.Api.Tests.Infrastructure;
using Xunit;
using static System.Net.HttpStatusCode;

namespace TTRPGMaker.Api.Tests;

public class CommentTests : ApiTest
{
    public CommentTests(ApiFactory factory) : base(factory)
    {
    }

    private static readonly TimeSpan Week = TimeSpan.FromDays(7);
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <summary>Publishes a fresh library ability of the user's and returns the posting id.</summary>
    private static async Task<string> Posting(ApiClient api, object? collaborators = null, bool publish = true)
    {
        var ability = (await api.Post("/api/abilities", new { name = $"Ability {Guid.NewGuid():N}", description = (string?)null })).Expect(Created);
        var query = publish ? "?publish=true" : "";
        return (await api.Post("/api/postings" + query, new { kind = "Ability", sourceId = ability.Id, collaborators })).Expect(Created).Id;
    }

    private static async Task<string> Comment(ApiClient api, string postingId, string body = "Nice") =>
        (await api.Post($"/api/postings/{postingId}/comments", new { body })).Expect(Created).Id;

    private static async Task<string> Reply(ApiClient api, string commentId, string body = "Agreed") =>
        (await api.Post($"/api/comments/{commentId}/replies", new { body })).Expect(Created).Id;

    /// <summary>The user's notifications of one type about one posting, newest first.</summary>
    private static async Task<List<JsonNode>> Notifications(ApiClient api, string type, string postingId) =>
        (await api.Get("/api/notifications")).Expect(OK).Array
            .Where(n => n.S("type") == type && n.S("postingId") == postingId)
            .Select(n => n!)
            .ToList();

    [Fact]
    public async Task Comments_nest_and_can_be_edited_liked_and_deleted()
    {
        var publisher = await NewUser();
        var alice = await NewUser();
        var bob = await NewUser();
        var carol = await NewUser();

        var draft = await Posting(publisher, publish: false);
        Assert.Equal("CommentsClosed", (await publisher.Post($"/api/postings/{draft}/comments", new { body = "x" })).Expect(Conflict).Code);

        var posting = await Posting(publisher);
        (await alice.Post($"/api/postings/{posting}/comments", new { body = "   " })).Expect(BadRequest);
        (await alice.Post($"/api/postings/{posting}/comments", new { body = new string('a', 5001) })).Expect(BadRequest);
        (await alice.Post($"/api/postings/{posting}/comments", new { })).Expect(BadRequest);

        var first = await Comment(alice, posting, "  First!  ");
        var reply = await Reply(bob, first);
        var deep = await Reply(alice, reply);
        await Task.Delay(5); // distinct creation times for the sort checks
        var second = await Comment(carol, posting, "Second");

        // Anyone can read; each level is listed on its own.
        var anon = Factory.NewClient();
        var top = (await anon.Get($"/api/postings/{posting}/comments")).Expect(OK);
        Assert.Equal(2, top.Body.I("totalCount"));
        Assert.Equal(new[] { second, first }, top.Body.A("items").Select(c => c.S("id"))); // newest first
        var firstNode = top.Body.A("items")[1];
        Assert.Equal("First!", firstNode.S("body"));
        Assert.Equal(alice.Username, firstNode!["author"].S("username"));
        Assert.Equal(1, firstNode.I("replyCount"));
        Assert.True(firstNode.IsNull("likedByMe"));
        Assert.Equal(reply, (await anon.Get($"/api/comments/{first}/replies")).Expect(OK).Body.A("items")[0].S("id"));
        Assert.Equal(deep, (await anon.Get($"/api/comments/{reply}/replies")).Expect(OK).Body.A("items")[0].S("id"));
        Assert.Equal(4, (await anon.Get($"/api/postings/{posting}")).Expect(OK).Body.I("commentCount"));

        // Likes: idempotent, and they drive the Likes sort.
        Assert.Equal(1, (await bob.Put($"/api/comments/{first}/like", null)).Expect(OK).Body.I("likeCount"));
        Assert.Equal(1, (await bob.Put($"/api/comments/{first}/like", null)).Expect(OK).Body.I("likeCount"));
        Assert.Equal(first, (await bob.Get($"/api/postings/{posting}/comments?sort=Likes")).Expect(OK).Body.A("items")[0].S("id"));
        Assert.Equal(first, (await bob.Get($"/api/postings/{posting}/comments?sort=Oldest")).Expect(OK).Body.A("items")[0].S("id"));
        Assert.True((await bob.Get($"/api/comments/{first}")).Expect(OK).Body!["likedByMe"]!.GetValue<bool>());
        Assert.Equal(0, (await bob.Delete($"/api/comments/{first}/like")).Expect(OK).Body.I("likeCount"));

        // Only the author edits.
        var edited = (await alice.Put($"/api/comments/{first}", new { body = "First (edited)" })).Expect(OK);
        Assert.Equal("First (edited)", edited.S("body"));
        Assert.False(edited.Body.IsNull("editedAt"));
        (await bob.Put($"/api/comments/{first}", new { body = "hijack" })).Expect(NotFound);
        (await bob.Delete($"/api/comments/{first}")).Expect(NotFound);

        // Deleting a comment with replies leaves a placeholder.
        (await bob.Delete($"/api/comments/{reply}")).Expect(NoContent);
        var placeholder = (await anon.Get($"/api/comments/{reply}")).Expect(OK);
        Assert.True(placeholder.Body!["isDeleted"]!.GetValue<bool>());
        Assert.True(placeholder.Body.IsNull("author"));
        Assert.True(placeholder.Body.IsNull("body"));
        Assert.Equal("CommentDeleted", (await carol.Put($"/api/comments/{reply}/like", null)).Expect(Conflict).Code);
        Assert.Equal("CommentDeleted", (await carol.Post($"/api/comments/{reply}/replies", new { body = "?" })).Expect(Conflict).Code);
        Assert.Equal(3, (await anon.Get($"/api/postings/{posting}")).Expect(OK).Body.I("commentCount"));

        // Deleting its last reply takes the placeholder with it.
        (await alice.Delete($"/api/comments/{deep}")).Expect(NoContent);
        (await anon.Get($"/api/comments/{reply}")).Expect(NotFound);
        Assert.Equal(0, (await anon.Get($"/api/comments/{first}")).Expect(OK).Body.I("replyCount"));
        Assert.Equal(2, (await anon.Get($"/api/postings/{posting}")).Expect(OK).Body.I("commentCount"));

        // Turning comments off hides them all; only the publisher can.
        (await alice.Patch($"/api/postings/{posting}", new { commentsEnabled = false })).Expect(NotFound);
        Assert.False((await publisher.Patch($"/api/postings/{posting}", new { commentsEnabled = false })).Expect(OK).Body!["commentsEnabled"]!.GetValue<bool>());
        Assert.Empty((await anon.Get($"/api/postings/{posting}/comments")).Expect(OK).Body.A("items"));
        (await anon.Get($"/api/comments/{first}")).Expect(NotFound);
        (await alice.Put($"/api/comments/{first}", new { body = "x" })).Expect(NotFound);
        Assert.Equal("CommentsDisabled", (await bob.Post($"/api/postings/{posting}/comments", new { body = "x" })).Expect(Conflict).Code);
        (await publisher.Patch($"/api/postings/{posting}", new { commentsEnabled = true })).Expect(OK);
        Assert.Equal(2, (await anon.Get($"/api/postings/{posting}/comments")).Expect(OK).Body.I("totalCount"));

        // A deleted account's comments stay as "Deleted user"; its likes stop counting.
        (await alice.Put($"/api/comments/{second}/like", null)).Expect(OK);
        (await alice.Delete("/api/users/me", new { password = ApiClient.Password })).Expect(NoContent);
        var orphan = (await anon.Get($"/api/comments/{first}")).Expect(OK);
        Assert.True(orphan.Body.IsNull("author"));
        Assert.False(orphan.Body!["isDeleted"]!.GetValue<bool>());
        Assert.Equal("First (edited)", orphan.S("body"));
        Assert.Equal(0, (await anon.Get($"/api/comments/{second}")).Expect(OK).Body.I("likeCount"));

        // Deleting the posting deletes its comments.
        (await publisher.Delete($"/api/postings/{posting}")).Expect(NoContent);
        (await anon.Get($"/api/comments/{second}")).Expect(NotFound);
        Assert.Equal(0, (await anon.Get($"/api/postings/{posting}")).Expect(OK).Body.I("commentCount"));
        Assert.Equal("CommentsClosed", (await bob.Post($"/api/postings/{posting}/comments", new { body = "x" })).Expect(Conflict).Code);
    }

    [Fact]
    public async Task Notification_settings_default_and_can_be_changed()
    {
        var api = await NewUser();
        var settings = (await api.Get("/api/users/me/notification-settings")).Expect(OK);
        Assert.Equal("Sometimes", settings.S("postNotifications"));
        Assert.Equal("Sometimes", settings.S("commentNotifications"));
        Assert.False(settings.Body!["collaborationNotifications"]!.GetValue<bool>());

        var patched = (await api.Patch("/api/users/me/notification-settings", new { commentNotifications = "Often" })).Expect(OK);
        Assert.Equal("Often", patched.S("commentNotifications"));
        Assert.Equal("Sometimes", patched.S("postNotifications"));
        (await api.Patch("/api/users/me/notification-settings", new { postNotifications = "Always" })).Expect(BadRequest);
        (await api.Put("/api/users/me/notification-settings", new { postNotifications = "Never" })).Expect(BadRequest); // PUT needs all three
        var put = (await api.Put("/api/users/me/notification-settings",
            new { postNotifications = "Never", commentNotifications = "Never", collaborationNotifications = true })).Expect(OK);
        Assert.Equal("Never", put.S("postNotifications"));
        Assert.True(put.Body!["collaborationNotifications"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Posting_activity_is_notified_then_summarized_on_a_timer()
    {
        var publisher = await NewUser();
        var alice = await NewUser();
        var bob = await NewUser();
        var carol = await NewUser();
        var posting = await Posting(publisher);

        // Sometimes: the first like is immediate; the rest of the week is collected.
        (await publisher.Put($"/api/postings/{posting}/like", null)).Expect(OK); // your own: never notified
        (await alice.Put($"/api/postings/{posting}/like", null)).Expect(OK);
        var likes = await Notifications(publisher, "PostingLiked", posting);
        Assert.Single(likes);
        Assert.Equal(alice.Username, likes[0]["actor"].S("username"));
        Assert.Equal(1, likes[0].I("count"));

        (await bob.Put($"/api/postings/{posting}/like", null)).Expect(OK);
        (await carol.Put($"/api/postings/{posting}/like", null)).Expect(OK);
        (await bob.Delete($"/api/postings/{posting}/like")).Expect(OK);
        (await bob.Put($"/api/postings/{posting}/like", null)).Expect(OK); // the same person counts once
        Assert.Single(await Notifications(publisher, "PostingLiked", posting));

        // Downloads have their own timer.
        (await alice.Post($"/api/postings/{posting}/download", new { })).Expect(Created);
        Assert.Single(await Notifications(publisher, "PostingDownloaded", posting));

        // A week later the collected likes arrive as one summary.
        Factory.Clock.Advance(Week + TimeSpan.FromMinutes(1));
        likes = await Notifications(publisher, "PostingLiked", posting);
        Assert.Equal(2, likes.Count);
        Assert.Equal(2, likes[0].I("count"));
        Assert.Equal(carol.Username, likes[0]["actor"].S("username")); // the latest new person

        // A quiet week: the next like is immediate again.
        Factory.Clock.Advance(Week + TimeSpan.FromMinutes(1));
        Assert.Equal(2, (await Notifications(publisher, "PostingLiked", posting)).Count);
        var dave = await NewUser();
        (await dave.Put($"/api/postings/{posting}/like", null)).Expect(OK);
        likes = await Notifications(publisher, "PostingLiked", posting);
        Assert.Equal(3, likes.Count);
        Assert.Equal(dave.Username, likes[0]["actor"].S("username"));

        // Often: a one-day timer.
        (await publisher.Patch("/api/users/me/notification-settings", new { postNotifications = "Often" })).Expect(OK);
        var daily = await Posting(publisher);
        await Comment(alice, daily);
        var commentId = await Comment(bob, daily);
        var comments = await Notifications(publisher, "PostingCommented", daily);
        Assert.Single(comments);
        Assert.False(comments[0].IsNull("replyId"));
        await Reply(carol, commentId); // replies go to the comment's author, not the publisher
        Factory.Clock.Advance(Day + TimeSpan.FromMinutes(1));
        comments = await Notifications(publisher, "PostingCommented", daily);
        Assert.Equal(2, comments.Count);
        Assert.Equal(1, comments[0].I("count"));
        Assert.True(comments[0].IsNull("replyId"));

        // Never: nothing.
        (await publisher.Patch("/api/users/me/notification-settings", new { postNotifications = "Never" })).Expect(OK);
        var silent = await Posting(publisher);
        (await alice.Put($"/api/postings/{silent}/like", null)).Expect(OK);
        Assert.Empty(await Notifications(publisher, "PostingLiked", silent));
    }

    [Fact]
    public async Task Comment_activity_follows_the_comment_setting()
    {
        var publisher = await NewUser();
        var author = await NewUser();
        var alice = await NewUser();
        var bob = await NewUser();
        var carol = await NewUser();
        var dave = await NewUser();
        var posting = await Posting(publisher);
        var comment = await Comment(author, posting);

        // Sometimes: the first five replies are immediate (whoever sends them), then the timer.
        foreach (var replier in new[] { alice, alice, alice, bob, bob })
        {
            await Reply(replier, comment);
        }

        await Reply(author, comment); // your own reply: never notified
        Assert.Equal(5, (await Notifications(author, "CommentReplied", posting)).Count);
        await Reply(carol, comment); // the timer is quiet, so this one is immediate and starts it
        await Reply(dave, comment);
        await Reply(dave, comment);
        var replies = await Notifications(author, "CommentReplied", posting);
        Assert.Equal(6, replies.Count);
        Assert.Equal(carol.Username, replies[0]["actor"].S("username"));
        Assert.Equal(comment, replies[0].S("commentId"));

        // Likes: the first is immediate, then the timer (separate from replies').
        (await alice.Put($"/api/comments/{comment}/like", null)).Expect(OK);
        (await bob.Put($"/api/comments/{comment}/like", null)).Expect(OK);
        Assert.Single(await Notifications(author, "CommentLiked", posting));

        Factory.Clock.Advance(Week + TimeSpan.FromMinutes(1));
        replies = await Notifications(author, "CommentReplied", posting);
        Assert.Equal(7, replies.Count);
        Assert.Equal(1, replies[0].I("count")); // dave, once
        var likes = await Notifications(author, "CommentLiked", posting);
        Assert.Equal(2, likes.Count);
        Assert.Equal(1, likes[0].I("count"));

        // Often: every reply at once.
        (await author.Patch("/api/users/me/notification-settings", new { commentNotifications = "Often" })).Expect(OK);
        var chatty = await Comment(author, posting);
        for (var i = 0; i < 7; i++)
        {
            await Reply(alice, chatty);
        }

        Assert.Equal(7, (await Notifications(author, "CommentReplied", posting)).Count(n => n.S("commentId") == chatty));
    }

    [Fact]
    public async Task Collaborators_hear_about_postings_only_when_they_opt_in()
    {
        var publisher = await NewUser();
        var keen = await NewUser();
        var quiet = await NewUser();
        var fan = await NewUser();

        var posting = await Posting(publisher, collaborators: new[] { keen.Username, quiet.Username }, publish: false);
        (await keen.Post($"/api/postings/{posting}/collaborators/me/accept")).Expect(OK);
        (await quiet.Post($"/api/postings/{posting}/collaborators/me/accept")).Expect(OK);
        (await publisher.Post($"/api/postings/{posting}/publish")).Expect(OK);
        (await keen.Patch("/api/users/me/notification-settings", new { collaborationNotifications = true })).Expect(OK);

        (await fan.Put($"/api/postings/{posting}/like", null)).Expect(OK);
        Assert.Single(await Notifications(publisher, "PostingLiked", posting));
        Assert.Single(await Notifications(keen, "PostingLiked", posting));
        Assert.Empty(await Notifications(quiet, "PostingLiked", posting));
    }
}
