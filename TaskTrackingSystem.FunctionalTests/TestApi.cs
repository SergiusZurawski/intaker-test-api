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

namespace TaskTrackingSystem.FunctionalTests;

/// <summary>
/// Hosts the real API in memory against a dedicated SQL Server database
/// (the one from docker compose by default). The database is dropped and recreated
/// (migrations + seed data) once per test run.
/// </summary>
public class TestApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Override with the FUNCTIONAL_TESTS_CONNECTION_STRING environment variable.</summary>
    public static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("FUNCTIONAL_TESTS_CONNECTION_STRING")
        ?? "Server=tcp:127.0.0.1,1437;Database=TaskTrackingDb_FunctionalTests;User Id=sa;Password=YourStrong!Passw0rd2024;TrustServerCertificate=true;";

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
            // No Redis needed for the tests: the existing sprint/task handlers only use the cache.
            services.RemoveAll<IDistributedCache>();
            services.AddDistributedMemoryCache();
        });
    }

    /// <summary>Drops the test database so the API recreates it on start (it runs Migrate()).</summary>
    public static void DropTestDatabase()
    {
        var database = new SqlConnectionStringBuilder(ConnectionString).InitialCatalog;
        if (!database.EndsWith("FunctionalTests", StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"Refusing to drop '{database}': the functional test database name must end with 'FunctionalTests'.");

        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(ConnectionString).Options;
        using var db = new ApplicationDbContext(options);
        db.Database.EnsureDeleted();
    }
}

[SetUpFixture]
public class TestApi
{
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

    /// <summary>Runs a query against the test database directly (to check what the API does not return).</summary>
    public static async Task<T> QueryDbAsync<T>(Func<ApplicationDbContext, Task<T>> query)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await query(db);
    }
}
