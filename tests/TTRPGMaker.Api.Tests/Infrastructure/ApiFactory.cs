using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TTRPGMaker.Data;
using Xunit;

namespace TTRPGMaker.Api.Tests.Infrastructure;

/// <summary>
/// Runs the real API in memory against a separate test database.
///
/// The connection string is the API's own (appsettings.Development.json) with
/// the database name changed to "{name}_test", or the full connection string
/// in the TTRPGMAKER_TEST_CONNECTION environment variable if that is set. The
/// database name must end in "_test": the test run drops it and migrates it
/// from scratch, so it can never be the development database.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string ConnectionVariable = "TTRPGMAKER_TEST_CONNECTION";

    private string? _connectionString;

    /// <summary>The API's clock (used by notification timers). Tests move it forward.</summary>
    public TestClock Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Loads appsettings.Development.json (JWT settings, connection string) like `dotnet run`.
        builder.UseEnvironment("Development");

        builder.ConfigureServices((context, services) =>
        {
            _connectionString = TestConnectionString(context.Configuration);

            var registered = services.Single(d => d.ServiceType == typeof(DbContextOptions<TTRPGMakerDbContext>));
            services.Remove(registered);
            services.AddDbContext<TTRPGMakerDbContext>(options => options.UseNpgsql(_connectionString));

            services.Remove(services.Single(d => d.ServiceType == typeof(TimeProvider)));
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    private static string TestConnectionString(IConfiguration configuration)
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(ConnectionVariable);
        var connection = new NpgsqlConnectionStringBuilder(
            !string.IsNullOrWhiteSpace(fromEnvironment)
                ? fromEnvironment
                : configuration.GetConnectionString("Default")
                  ?? throw new InvalidOperationException(
                      $"No connection string: set ConnectionStrings:Default for the API or {ConnectionVariable}."));

        if (string.IsNullOrWhiteSpace(fromEnvironment))
        {
            connection.Database = (connection.Database ?? "ttrpgmaker") + "_test";
        }

        if (connection.Database is null || !connection.Database.EndsWith("_test", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The test database name must end in '_test' (it is dropped and recreated on every run). Got '{connection.Database}'.");
        }

        return connection.ConnectionString;
    }

    /// <summary>Drops and re-migrates the test database once per test run.</summary>
    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TTRPGMakerDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    /// <summary>A database context on the test database, for checks the API can't show.</summary>
    public TTRPGMakerDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<TTRPGMakerDbContext>().UseNpgsql(_connectionString).Options);

    /// <summary>A fresh signed-out client with its own cookie jar (or none, to send cookies by hand).</summary>
    public ApiClient NewClient(bool handleCookies = true) =>
        new(CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = handleCookies }));

    /// <summary>A fresh client signed in as a newly registered user.</summary>
    public async Task<ApiClient> NewUserAsync()
    {
        var client = NewClient();
        await client.RegisterAsync();
        return client;
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "Api";
}
