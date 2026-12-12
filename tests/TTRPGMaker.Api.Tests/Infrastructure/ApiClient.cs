using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace TTRPGMaker.Api.Tests.Infrastructure;

/// <summary>
/// A small JSON client for the API: one per user (it keeps that user's access
/// token, and its HttpClient keeps the refresh cookie).
/// </summary>
public sealed class ApiClient
{
    public const string Password = "TestPassword123!";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    public ApiClient(HttpClient http)
    {
        _http = http;
    }

    public string? AccessToken { get; set; }

    /// <summary>
    /// Sent as the Cookie header when set. Only useful on a client made with
    /// <see cref="ApiFactory.NewClient(bool)"/>(handleCookies: false), to replay an old refresh cookie.
    /// </summary>
    public string? Cookie { get; set; }
    public string Username { get; private set; } = "";
    public string Email { get; private set; } = "";
    public string UserId { get; private set; } = "";

    public async Task RegisterAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        Username = "test_" + suffix;
        Email = $"test_{suffix}@example.test";
        var response = await Post("/api/auth/register", new { username = Username, email = Email, password = Password });
        response.Expect(HttpStatusCode.OK);
        AccessToken = response.S("accessToken");
        UserId = response.S("userId")!;
    }

    public Task<ApiResponse> Get(string path) => Send(HttpMethod.Get, path, null);
    public Task<ApiResponse> Post(string path, object? body = null) => Send(HttpMethod.Post, path, body);
    public Task<ApiResponse> Put(string path, object? body) => Send(HttpMethod.Put, path, body);
    public Task<ApiResponse> Patch(string path, object? body) => Send(HttpMethod.Patch, path, body);
    public Task<ApiResponse> Delete(string path, object? body = null) => Send(HttpMethod.Delete, path, body);

    public async Task<ApiResponse> Send(HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = body is string raw
                ? new StringContent(raw, Encoding.UTF8, "application/json")
                : JsonContent.Create(body, options: Json);
        }

        if (AccessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        }

        if (Cookie is not null)
        {
            request.Headers.Add("Cookie", Cookie);
        }

        using var response = await _http.SendAsync(request);
        var setCookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToList() : new List<string>();
        var text = await response.Content.ReadAsStringAsync();
        JsonNode? node = null;
        if (text.Length > 0 && response.Content.Headers.ContentType?.MediaType?.Contains("json") == true)
        {
            node = JsonNode.Parse(text);
        }

        return new ApiResponse(method, path, response.StatusCode, node, text) { SetCookies = setCookies };
    }

    /// <summary>Creates a definition attribute (POST /api/abilities/{id}/attributes), asserting a 201.</summary>
    public async Task<ApiResponse> AddAttribute(string abilityId, string name, string type, string? defaultValue = null, string? formula = null) =>
        (await Post($"/api/abilities/{abilityId}/attributes", new
        {
            name,
            description = (string?)null,
            type,
            defaultValue,
            formula,
            isDisplayedInCard = true,
        })).Expect(HttpStatusCode.Created);
}

/// <summary>An API response: status, parsed JSON body (if any) and the raw text.</summary>
public sealed record ApiResponse(HttpMethod Method, string Path, HttpStatusCode Status, JsonNode? Body, string Text)
{
    /// <summary>Asserts the status code, showing the request and body on failure. Returns this response.</summary>
    public ApiResponse Expect(HttpStatusCode expected)
    {
        Assert.True(Status == expected, $"{Method} {Path}: expected {(int)expected} {expected}, got {(int)Status} {Status}. Body: {Text}");
        return this;
    }

    /// <summary>The response's Set-Cookie headers.</summary>
    public List<string> SetCookies { get; init; } = new();

    /// <summary>"refreshToken=..." from Set-Cookie (without attributes), or null if not set.</summary>
    public string? RefreshCookie => SetCookies
        .Select(c => c.Split(';')[0])
        .FirstOrDefault(c => c.StartsWith("refreshToken=", StringComparison.Ordinal) && c.Length > "refreshToken=".Length);

    public JsonNode this[string property] => Body?[property] ?? throw new KeyNotFoundException($"'{property}' missing from {Text}");
    public JsonNode this[int index] => Body?[index] ?? throw new KeyNotFoundException($"[{index}] missing from {Text}");

    public string Id => S("id")!;
    public string? S(string property) => Body?[property]?.GetValue<string>();
    public string? Code => Body is JsonObject ? Body["code"]?.GetValue<string>() : null;
    public JsonArray Array => Body as JsonArray ?? throw new InvalidOperationException($"Not an array: {Text}");
    public List<string?> Names => Array.Select(n => n?["name"]?.GetValue<string>()).ToList();
}

public static class JsonExtensions
{
    public static string? S(this JsonNode? node, string property) => node?[property]?.GetValue<string>();
    public static int I(this JsonNode? node, string property) => node![property]!.GetValue<int>();
    public static bool IsNull(this JsonNode? node, string property) => node?[property] is null;
    public static JsonArray A(this JsonNode? node, string property) => node![property]!.AsArray();

    /// <summary>An ability on a character sheet (or default-character template) by name, in a category or uncategorized.</summary>
    public static JsonNode? FindAbility(this JsonNode? sheet, string name, string nameProperty = "name") =>
        sheet!.A("categories").SelectMany(c => c!.A("abilities"))
            .Concat(sheet!.A("uncategorizedAbilities"))
            .FirstOrDefault(a => a.S(nameProperty) == name);

    /// <summary>"Name:displayOrder" for each item, to check names and positions together.</summary>
    public static List<string> Ordered(this JsonArray items, string nameProperty = "name") =>
        items.Select(x => $"{x.S(nameProperty)}:{x.I("displayOrder")}").ToList();

    /// <summary>An ability instance's attributes keyed by name.</summary>
    public static Dictionary<string, JsonNode> AttributesByName(this JsonNode? ability) =>
        ability!.A("attributes").ToDictionary(a => a.S("name")!, a => a!);
}
