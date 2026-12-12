using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Tests.Infrastructure;
using Xunit;
using static System.Net.HttpStatusCode;

namespace TTRPGMaker.Api.Tests;

public class AuthTests : ApiTest
{
    public AuthTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Register_validates_and_rejects_duplicates()
    {
        var api = await NewUser();
        var anon = Factory.NewClient();
        (await anon.Post("/api/auth/register", new { username = api.Username, email = "other_" + api.Email, password = ApiClient.Password })).Expect(Conflict);
        (await anon.Post("/api/auth/register", new { username = api.Username + "x", email = api.Email.ToUpperInvariant(), password = ApiClient.Password })).Expect(Conflict);
        (await anon.Post("/api/auth/register", new { username = "short_pw_" + NewId()[..8], email = $"{NewId()}@example.test", password = "short" })).Expect(BadRequest);
        (await anon.Post("/api/auth/register", new { username = "", email = "", password = "" })).Expect(BadRequest);
    }

    [Fact]
    public async Task Login_with_username_or_email()
    {
        var api = await NewUser();
        var anon = Factory.NewClient();
        (await anon.Post("/api/auth/login", new { identifier = api.Username, password = ApiClient.Password, rememberMe = false })).Expect(OK);
        (await anon.Post("/api/auth/login", new { identifier = api.Email.ToUpperInvariant(), password = ApiClient.Password, rememberMe = false })).Expect(OK);
        (await anon.Post("/api/auth/login", new { identifier = api.Username, password = "WrongPassword1!", rememberMe = false })).Expect(Unauthorized);
        (await anon.Post("/api/auth/login", new { identifier = api.Username.ToUpperInvariant(), password = ApiClient.Password, rememberMe = false })).Expect(Unauthorized); // usernames are case-sensitive
        (await anon.Post("/api/auth/login", new { identifier = api.Username, password = "", rememberMe = false })).Expect(BadRequest);
        (await anon.Get("/api/characters")).Expect(Unauthorized);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_logout_revokes_it()
    {
        var api = Factory.NewClient(handleCookies: false);
        await api.RegisterAsync();
        var login = (await api.Post("/api/auth/login", new { identifier = api.Username, password = ApiClient.Password, rememberMe = true })).Expect(OK);
        var first = login.RefreshCookie;
        Assert.NotNull(first);

        api.Cookie = first;
        var refreshed = (await api.Post("/api/auth/refresh")).Expect(OK);
        var second = refreshed.RefreshCookie;
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
        api.AccessToken = refreshed.S("accessToken");
        (await api.Get("/api/characters")).Expect(OK);

        (await api.Post("/api/auth/refresh")).Expect(Unauthorized); // the first token was spent by rotation

        api.Cookie = second;
        (await api.Post("/api/auth/logout")).Expect(NoContent);
        (await api.Post("/api/auth/refresh")).Expect(Unauthorized);

        api.Cookie = null;
        (await api.Post("/api/auth/refresh")).Expect(Unauthorized);
    }
}

/// <summary>DELETE /api/users/me.</summary>
public class AccountDeletionTests : ApiTest
{
    public AccountDeletionTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Deleting_an_account_removes_everything_it_owns()
    {
        var api = await NewUser();

        // A bit of everything, including the Restrict foreign keys: a character made from
        // a package template (Character.PackageId) holding copies of package and library
        // abilities (AbilityInstance.SourceId), with formulas and dependency rows.
        var pkg = (await api.Post("/api/packages", new { name = "Doomed", description = (string?)null })).Expect(Created);
        var strength = (await api.Post("/api/abilities", new { name = "Strength", description = (string?)null, packageId = pkg.Id })).Expect(Created);
        await api.AddAttribute(strength.Id, "Score", "Number", "12");
        await api.AddAttribute(strength.Id, "Modifier", "Number", formula: "floor((this.[Score] - 10) / 2)");
        var lib = (await api.Post("/api/abilities", new { name = "Lucky", description = (string?)null })).Expect(Created);
        await api.AddAttribute(lib.Id, "Bonus", "Number", formula: "[Strength].[Modifier] + 1");
        var tag = (await api.Post("/api/tags", new { name = "doomed-" + NewId()[..8] })).Expect(OK); // get-or-create
        (await api.Post($"/api/abilities/{lib.Id}/tags/{tag.Id}")).Expect(NoContent);
        var tpl = (await api.Post($"/api/packages/{pkg.Id}/default-characters", new { name = "T", description = (string?)null })).Expect(Created);
        (await api.Post($"/api/default-characters/{tpl.Id}/categories", new { name = "C" })).Expect(Created);
        (await api.Post($"/api/default-characters/{tpl.Id}/abilities", new { abilityId = strength.Id })).Expect(Created);
        var hero = (await api.Post("/api/characters", new { name = "Hero", defaultCharacterId = tpl.Id })).Expect(Created);
        (await api.Post($"/api/characters/{hero.Id}/abilities", new { sourceAbilityId = lib.Id })).Expect(Created);
        (await api.Post("/api/characters", new { name = "Solo" })).Expect(Created);

        // Someone else's data must survive.
        var bystander = await NewUser();
        var theirs = (await bystander.Post("/api/packages", new { name = "Doomed", description = (string?)null })).Expect(Created);
        var theirCharacter = (await bystander.Post("/api/characters", new { name = "Bystander" })).Expect(Created);

        (await api.Delete("/api/users/me", new { password = ApiClient.Password })).Expect(NoContent);

        var userId = Guid.Parse(api.UserId);
        await using (var db = Factory.CreateDbContext())
        {
            Assert.False(await db.Users.AnyAsync(u => u.Id == userId));
            Assert.False(await db.Packages.AnyAsync(p => p.OwnerId == userId));
            Assert.False(await db.AbilityDefinitions.AnyAsync(a => a.OwnerId == userId));
            Assert.False(await db.Characters.AnyAsync(c => c.OwnerId == userId));
            Assert.False(await db.RefreshTokens.AnyAsync(t => t.UserId == userId));
            Assert.False(await db.AbilityInstances.AnyAsync(a => a.CharacterId == Guid.Parse(hero.Id)));
            Assert.False(await db.DefaultCharacters.AnyAsync(d => d.Id == Guid.Parse(tpl.Id)));
        }

        (await bystander.Get($"/api/packages/{theirs.Id}")).Expect(OK);
        (await bystander.Get($"/api/characters/{theirCharacter.Id}")).Expect(OK);
        (await bystander.Get($"/api/tags")).Expect(OK); // tags are shared and stay
    }

    [Fact]
    public async Task A_deleted_accounts_tokens_stop_working_and_the_name_is_free_again()
    {
        var api = Factory.NewClient(handleCookies: false);
        await api.RegisterAsync();
        var login = (await api.Post("/api/auth/login", new { identifier = api.Username, password = ApiClient.Password, rememberMe = false })).Expect(OK);

        (await api.Delete("/api/users/me", new { password = ApiClient.Password })).Expect(NoContent);

        // The access token is still unexpired, but the account is gone.
        (await api.Get("/api/characters")).Expect(Unauthorized);
        (await api.Post("/api/packages", new { name = "Ghost", description = (string?)null })).Expect(Unauthorized);
        (await api.Delete("/api/users/me", new { password = ApiClient.Password })).Expect(Unauthorized);

        api.Cookie = login.RefreshCookie;
        (await api.Post("/api/auth/refresh")).Expect(Unauthorized);

        var anon = Factory.NewClient();
        (await anon.Post("/api/auth/login", new { identifier = api.Username, password = ApiClient.Password, rememberMe = false })).Expect(Unauthorized);
        (await anon.Post("/api/auth/register", new { username = api.Username, email = api.Email, password = ApiClient.Password })).Expect(OK);
    }

    [Fact]
    public async Task Deleting_requires_the_correct_password()
    {
        var api = await NewUser();
        var pkg = (await api.Post("/api/packages", new { name = "Kept", description = (string?)null })).Expect(Created);

        (await api.Delete("/api/users/me", new { password = "WrongPassword1!" })).Expect(Unauthorized);
        (await api.Delete("/api/users/me", new { password = new string('x', 73) })).Expect(Unauthorized);
        (await api.Delete("/api/users/me", new { password = "" })).Expect(BadRequest);
        (await api.Delete("/api/users/me", new { })).Expect(BadRequest);
        (await api.Delete("/api/users/me")).Expect(UnsupportedMediaType); // no JSON body at all
        (await Factory.NewClient().Delete("/api/users/me", new { password = ApiClient.Password })).Expect(Unauthorized); // signed out

        (await api.Get($"/api/packages/{pkg.Id}")).Expect(OK);
    }
}
