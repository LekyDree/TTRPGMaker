using Xunit;

namespace TTRPGMaker.Api.Tests.Infrastructure;

/// <summary>
/// Base class for API tests. All share one in-memory API and test database
/// (the "Api" collection), and every test registers its own users, so tests
/// never see each other's data.
/// </summary>
[Collection(ApiCollection.Name)]
public abstract class ApiTest
{
    protected ApiTest(ApiFactory factory)
    {
        Factory = factory;
    }

    protected ApiFactory Factory { get; }

    protected Task<ApiClient> NewUser() => Factory.NewUserAsync();

    protected static string NewId() => Guid.NewGuid().ToString();
}
