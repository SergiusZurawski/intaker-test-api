using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using TaskTrackingSystem.Application.Features.Comments.DTOs;

namespace TaskTrackingSystem.FunctionalTests;

/// <summary>Seed data users (password pass1234) and sprints used by the tests.</summary>
public static class Seed
{
    public const string Password = "pass1234";

    // "Main team" members
    public const string Jake = "jake.morrison@codehaus.dev";
    public const string Olivia = "olivia.reyes@mailhub.net";
    // "Data & Analytics" member
    public const string Elena = "elena.okonkwo@fastmail.io";
    // No team
    public const string Alice = "alice.hartman@devmail.io";
    public const string Admin = "admin@example.com";

    public static readonly Guid MainTeamSprint = Guid.Parse("c0000001-0000-0000-0000-000000000001");
}

/// <summary>An HTTP client logged in as one seed user, with helpers for the comment endpoints.</summary>
public class ApiClient
{
    private static readonly ConcurrentDictionary<string, string> Tokens = new();

    public HttpClient Http { get; }

    private ApiClient(HttpClient http) => Http = http;

    public static ApiClient Anonymous() => new(TestApi.Factory.CreateClient());

    public static async Task<ApiClient> As(string email)
    {
        var client = TestApi.Factory.CreateClient();
        if (!Tokens.TryGetValue(email, out var token))
        {
            var response = await client.PostAsJsonAsync("/api/Auth/login", new { email, password = Seed.Password });
            response.EnsureSuccessStatusCode();
            token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
            Tokens[email] = token;
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new ApiClient(client);
    }

    /// <summary>Creates a fresh task in the Main team's sprint so each test has its own thread.</summary>
    public async Task<Guid> CreateTaskAsync(string title = "Functional test task")
    {
        var response = await Http.PostAsJsonAsync("/api/Tasks", new { title, sprintId = Seed.MainTeamSprint });
        Assert.That(response.IsSuccessStatusCode, Is.True, await response.Content.ReadAsStringAsync()); // existing endpoint returns 200
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    public static string CommentsUrl(Guid taskId) => $"/api/tasks/{taskId}/comments";

    public Task<HttpResponseMessage> PostCommentAsync(Guid taskId, string body, Guid? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, CommentsUrl(taskId))
        {
            Content = JsonContent.Create(new { body })
        };
        if (idempotencyKey is { } key)
            request.Headers.Add("Idempotency-Key", key.ToString());
        return Http.SendAsync(request);
    }

    public async Task<CommentDto> AddCommentAsync(Guid taskId, string body)
    {
        var response = await PostCommentAsync(taskId, body);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CommentDto>())!;
    }

    public Task<HttpResponseMessage> GetCommentsAsync(Guid taskId, string? before = null) =>
        Http.GetAsync(before is null ? CommentsUrl(taskId) : $"{CommentsUrl(taskId)}?before={Uri.EscapeDataString(before)}");

    public async Task<CommentPageDto> GetPageAsync(Guid taskId, string? before = null)
    {
        var response = await GetCommentsAsync(taskId, before);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CommentPageDto>())!;
    }

    public Task<HttpResponseMessage> EditCommentAsync(Guid taskId, Guid commentId, string body, string rowVersion) =>
        Http.PutAsJsonAsync($"{CommentsUrl(taskId)}/{commentId}", new { body, rowVersion });

    public Task<HttpResponseMessage> DeleteCommentAsync(Guid taskId, Guid commentId, string rowVersion) =>
        Http.DeleteAsync($"{CommentsUrl(taskId)}/{commentId}?rowVersion={Uri.EscapeDataString(rowVersion)}");

    public async Task<JsonElement> GetJsonAsync(string url)
    {
        var response = await Http.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
