using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaskTrackingSystem.AuthorizationTests;

/// <summary>
/// Every endpoint that takes the ID of a task, sprint or team, called on the Main team's data by:
/// users outside the team (404, nothing changes), a team member and an Admin (allowed).
/// </summary>
public class TeamScopeTests
{
    private const string Title = "Main team task";

    private static readonly string[] Outsiders = [Seed.Grace, Seed.Clara];
    private static readonly string[] Allowed = [Seed.Olivia, Seed.Admin];
    private static readonly string[] Endpoints =
    [
        "GET task", "PUT task", "PATCH task status", "DELETE task", "POST task",
        "GET sprint board", "PUT sprint", "GET team members"
    ];

    private Guid _taskId;

    [SetUp]
    public async Task CreateMainTeamTask()
    {
        var admin = await TestApi.ClientFor(Seed.Admin);
        var response = await admin.PostAsJsonAsync("/api/tasks", new { title = Title, sprintId = Seed.MainTeamSprint });
        response.EnsureSuccessStatusCode();
        _taskId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> Call(HttpClient client, string endpoint, Guid taskId, Guid sprintId, Guid teamId) =>
        endpoint switch
        {
            "GET task" => client.GetAsync($"/api/tasks/{taskId}"),
            "PUT task" => client.PutAsJsonAsync($"/api/tasks/{taskId}", new { title = "changed" }),
            "PATCH task status" => client.PatchAsJsonAsync($"/api/tasks/{taskId}/status", new { status = 2 }),
            "DELETE task" => client.DeleteAsync($"/api/tasks/{taskId}"),
            "POST task" => client.PostAsJsonAsync("/api/tasks", new { title = "planted", sprintId }),
            "GET sprint board" => client.GetAsync($"/api/sprints/{sprintId}/board"),
            "PUT sprint" => client.PutAsJsonAsync($"/api/sprints/{sprintId}",
                new { name = "Sprint 1", startDate = "2026-02-16T00:00:00Z", endDate = "2026-03-16T00:00:00Z" }),
            "GET team members" => client.GetAsync($"/api/teams/{teamId}/members"),
            _ => throw new ArgumentOutOfRangeException(nameof(endpoint), endpoint, null)
        };

    private Task<HttpResponseMessage> CallOnMainTeam(HttpClient client, string endpoint) =>
        Call(client, endpoint, _taskId, Seed.MainTeamSprint, Seed.MainTeam);

    [Test]
    public async Task Users_outside_the_team_get_not_found(
        [ValueSource(nameof(Endpoints))] string endpoint, [ValueSource(nameof(Outsiders))] string email)
    {
        var response = await CallOnMainTeam(await TestApi.ClientFor(email), endpoint);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Team_members_and_admins_are_allowed(
        [ValueSource(nameof(Endpoints))] string endpoint, [ValueSource(nameof(Allowed))] string email)
    {
        var response = await CallOnMainTeam(await TestApi.ClientFor(email), endpoint);

        Assert.That(response.IsSuccessStatusCode, Is.True, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    [Test]
    public async Task Rejected_writes_change_nothing()
    {
        var grace = await TestApi.ClientFor(Seed.Grace);
        foreach (var endpoint in new[] { "PUT task", "PATCH task status", "DELETE task" })
            await CallOnMainTeam(grace, endpoint);

        var admin = await TestApi.ClientFor(Seed.Admin);
        var response = await admin.GetAsync($"/api/tasks/{_taskId}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the task must still exist");

        var task = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Multiple(() =>
        {
            Assert.That(task.GetProperty("title").GetString(), Is.EqualTo(Title));
            Assert.That(task.GetProperty("status").GetString(), Is.EqualTo("ToDo"));
        });
    }

    [Test]
    public async Task Another_teams_item_looks_exactly_like_one_that_does_not_exist(
        [ValueSource(nameof(Endpoints))] string endpoint)
    {
        var grace = await TestApi.ClientFor(Seed.Grace);
        var unknown = Guid.NewGuid();

        var existing = await CallOnMainTeam(grace, endpoint);
        var missing = await Call(grace, endpoint, unknown, unknown, unknown);

        var realId = endpoint.Contains("team") ? Seed.MainTeam : endpoint is "GET sprint board" or "PUT sprint" or "POST task" ? Seed.MainTeamSprint : _taskId;
        var existingBody = (await existing.Content.ReadAsStringAsync()).Replace(realId.ToString(), "<id>");
        var missingBody = (await missing.Content.ReadAsStringAsync()).Replace(unknown.ToString(), "<id>");
        Assert.Multiple(() =>
        {
            Assert.That(existing.StatusCode, Is.EqualTo(missing.StatusCode));
            Assert.That(existingBody, Is.EqualTo(missingBody));
        });
    }

    [Test]
    public async Task Cached_team_members_are_protected_too()
    {
        var olivia = await TestApi.ClientFor(Seed.Olivia);
        (await CallOnMainTeam(olivia, "GET team members")).EnsureSuccessStatusCode(); // now in the cache

        var response = await CallOnMainTeam(await TestApi.ClientFor(Seed.Grace), "GET team members");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Tasks_can_only_be_assigned_to_team_members_or_admins()
    {
        var olivia = await TestApi.ClientFor(Seed.Olivia);

        async Task<HttpStatusCode> Create(Guid assigneeId) =>
            (await olivia.PostAsJsonAsync("/api/tasks", new { title = "x", sprintId = Seed.MainTeamSprint, assigneeId })).StatusCode;
        async Task<HttpStatusCode> Update(Guid assigneeId) =>
            (await olivia.PutAsJsonAsync($"/api/tasks/{_taskId}", new { title = "x", assigneeId })).StatusCode;

        Assert.Multiple(async () =>
        {
            foreach (var (call, name) in new (Func<Guid, Task<HttpStatusCode>>, string)[] { (Create, "create"), (Update, "update") })
            {
                Assert.That(await call(Seed.JakeId), Is.EqualTo(HttpStatusCode.OK), $"{name}: teammate");
                Assert.That(await call(Seed.AdminId), Is.EqualTo(HttpStatusCode.OK), $"{name}: admin");
                Assert.That(await call(Seed.GraceId), Is.EqualTo(HttpStatusCode.BadRequest), $"{name}: another team");
                Assert.That(await call(Guid.NewGuid()), Is.EqualTo(HttpStatusCode.BadRequest), $"{name}: unknown user");
            }
        });
    }

    [Test]
    public async Task Moving_a_user_to_another_team_takes_effect_immediately()
    {
        const string email = "derek.patel@mailbox.org"; // no team in the seed data, not used by other tests
        var derekId = Guid.Parse("b0000001-0000-0000-0000-000000000015");
        var admin = await TestApi.ClientFor(Seed.Admin);
        var derek = await TestApi.ClientFor(email); // the same token is used throughout

        (await admin.PostAsJsonAsync($"/api/teams/{Seed.MainTeam}/members", new { email })).EnsureSuccessStatusCode();
        Assert.That((await CallOnMainTeam(derek, "GET task")).StatusCode, Is.EqualTo(HttpStatusCode.OK), "after joining");
        (await admin.PutAsJsonAsync($"/api/tasks/{_taskId}", new { title = "x", assigneeId = derekId })).EnsureSuccessStatusCode();

        (await admin.PostAsJsonAsync($"/api/teams/{Seed.PlatformTeam}/members", new { email })).EnsureSuccessStatusCode();
        Assert.That((await CallOnMainTeam(derek, "GET task")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "after leaving");

        // The old team can still edit the task that is still assigned to Derek.
        var olivia = await TestApi.ClientFor(Seed.Olivia);
        var edit = await olivia.PutAsJsonAsync($"/api/tasks/{_taskId}", new { title = "y", assigneeId = derekId });
        Assert.That(edit.StatusCode, Is.EqualTo(HttpStatusCode.OK), "unchanged assignee who left the team");
    }
}
