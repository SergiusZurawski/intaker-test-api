using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaskTrackingSystem.API;
using TaskTrackingSystem.Infrastructure.Persistence;

namespace TaskTrackingSystem.AuthorizationTests;

/// <summary>
/// Hosts the real API in memory against its own SQL Server database (by default on the docker compose server).
/// The database is dropped and recreated (migrations + seed data) once per test run.
/// </summary>
public class TestApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Override with the AUTHORIZATION_TESTS_CONNECTION_STRING environment variable.</summary>
    public static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("AUTHORIZATION_TESTS_CONNECTION_STRING")
        ?? "Server=tcp:127.0.0.1,1437;Database=TaskTrackingDb_AuthorizationTests;User Id=sa;Password=YourStrong!Passw0rd2024;TrustServerCertificate=true;";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = ConnectionString
            }));

        builder.ConfigureTestServices(services =>
        {
            // In-memory instead of Redis, but still a working cache: cached data must be protected too.
            services.RemoveAll<IDistributedCache>();
            services.AddDistributedMemoryCache();
        });
    }

    public static void DropTestDatabase()
    {
        var database = new SqlConnectionStringBuilder(ConnectionString).InitialCatalog;
        if (!database.EndsWith("AuthorizationTests", StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"Refusing to drop '{database}': the test database name must end with 'AuthorizationTests'.");

        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(ConnectionString).Options;
        using var db = new ApplicationDbContext(options);
        db.Database.EnsureDeleted();
    }
}

[SetUpFixture]
public class TestApi
{
    private static readonly ConcurrentDictionary<string, string> Tokens = new();

    public static TestApiFactory Factory { get; private set; } = null!;

    [OneTimeSetUp]
    public void StartApi()
    {
        TestApiFactory.DropTestDatabase();
        Factory = new TestApiFactory();
        Factory.CreateClient().Dispose(); // starts the host => migrations + seed
    }

    [OneTimeTearDown]
    public void StopApi() => Factory.Dispose();

    /// <summary>An HTTP client logged in as a seed user.</summary>
    public static async Task<HttpClient> ClientFor(string email)
    {
        var client = Factory.CreateClient();
        if (!Tokens.TryGetValue(email, out var token))
        {
            var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = Seed.Password });
            response.EnsureSuccessStatusCode();
            token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
            Tokens[email] = token;
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}

/// <summary>Seed data users (password pass1234), teams and sprints used by the tests.</summary>
public static class Seed
{
    public const string Password = "pass1234";

    public const string Admin = "admin@example.com";
    public const string Olivia = "olivia.reyes@mailhub.net";   // Main team
    public const string Grace = "grace.lindqvist@nordic.dev";  // Platform Engineering
    public const string Clara = "clara.nguyen@outlook.dev";    // no team

    public static readonly Guid AdminId = Guid.Parse("b0000001-0000-0000-0000-000000000001");
    public static readonly Guid JakeId = Guid.Parse("b0000001-0000-0000-0000-000000000005");  // Main team
    public static readonly Guid GraceId = Guid.Parse("b0000001-0000-0000-0000-000000000006"); // Platform Engineering

    public static readonly Guid MainTeam = Guid.Parse("a0000001-0000-0000-0000-000000000002");
    public static readonly Guid PlatformTeam = Guid.Parse("a0000001-0000-0000-0000-000000000003");
    public static readonly Guid MainTeamSprint = Guid.Parse("c0000001-0000-0000-0000-000000000001");
}
