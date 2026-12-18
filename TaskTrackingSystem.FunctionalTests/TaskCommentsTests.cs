using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TaskTrackingSystem.Application.Features.Comments.DTOs;

namespace TaskTrackingSystem.FunctionalTests;

[TestFixture]
public class TaskCommentsTests
{
    private ApiClient _jake = null!;
    private ApiClient _olivia = null!;
    private ApiClient _admin = null!;
    private Guid _taskId;

    [SetUp]
    public async Task SetUp()
    {
        _jake = await ApiClient.As(Seed.Jake);
        _olivia = await ApiClient.As(Seed.Olivia);
        _admin = await ApiClient.As(Seed.Admin);
        _taskId = await _jake.CreateTaskAsync();
    }

    // --- Access ---

    [Test]
    public async Task Anonymous_requests_are_rejected()
    {
        var anonymous = ApiClient.Anonymous();

        Assert.That((await anonymous.GetCommentsAsync(_taskId)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await anonymous.PostCommentAsync(_taskId, "hi")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [TestCase(Seed.Elena)] // another team
    [TestCase(Seed.Alice)] // no team
    public async Task Users_outside_the_sprint_team_get_not_found(string email)
    {
        var outsider = await ApiClient.As(email);

        Assert.That((await outsider.GetCommentsAsync(_taskId)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await outsider.PostCommentAsync(_taskId, "hi")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Admin_and_team_members_can_read_and_add()
    {
        await _olivia.AddCommentAsync(_taskId, "from Olivia");
        await _admin.AddCommentAsync(_taskId, "from Admin");

        var page = await _jake.GetPageAsync(_taskId);

        Assert.That(page.Items.Select(c => c.AuthorName), Is.EqualTo(new[] { "Olivia Reyes", "Admin U" }));
    }

    [Test]
    public async Task Unknown_task_is_not_found()
    {
        Assert.That((await _admin.GetCommentsAsync(Guid.NewGuid())).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // --- Create ---

    [Test]
    public async Task Create_returns_201_with_trimmed_text_and_utc_dates()
    {
        var response = await _jake.PostCommentAsync(_taskId, "  PR is up  ");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var raw = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Multiple(() =>
        {
            Assert.That(raw.GetProperty("body").GetString(), Is.EqualTo("PR is up"));
            Assert.That(raw.GetProperty("authorName").GetString(), Is.EqualTo("Jake Morrison"));
            Assert.That(raw.GetProperty("createdAtUtc").GetString(), Does.EndWith("Z"));
            Assert.That(raw.GetProperty("canEdit").GetBoolean(), Is.True);
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task Empty_comment_is_rejected(string body)
    {
        Assert.That((await _jake.PostCommentAsync(_taskId, body)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Comment_longer_than_the_limit_is_rejected()
    {
        Assert.That((await _jake.PostCommentAsync(_taskId, new string('x', 2000))).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await _jake.PostCommentAsync(_taskId, new string('x', 2001))).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Parallel_requests_with_the_same_idempotency_key_create_one_comment()
    {
        var key = Guid.NewGuid();

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => _jake.PostCommentAsync(_taskId, "double click", key)));

        Assert.That(responses.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.Created));
        var ids = await Task.WhenAll(responses.Select(async r => (await r.Content.ReadFromJsonAsync<CommentDto>())!.Id));
        Assert.That(ids.Distinct().Count(), Is.EqualTo(1), "every response returns the same comment");

        var rows = await TestApi.QueryDbAsync(db => db.TaskComments.CountAsync(c => c.TaskId == _taskId));
        Assert.That(rows, Is.EqualTo(1));
    }

    [Test]
    public async Task Same_idempotency_key_on_another_task_is_rejected()
    {
        var key = Guid.NewGuid();
        var otherTask = await _jake.CreateTaskAsync("other");
        await _jake.PostCommentAsync(_taskId, "first", key);

        Assert.That((await _jake.PostCommentAsync(otherTask, "first", key)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Without_idempotency_key_each_request_creates_a_comment()
    {
        await _jake.PostCommentAsync(_taskId, "same text");
        await _jake.PostCommentAsync(_taskId, "same text");

        Assert.That((await _jake.GetPageAsync(_taskId)).Items, Has.Count.EqualTo(2));
    }

    // --- Paging ---

    [Test]
    public async Task Pages_walk_back_through_the_thread_without_gaps_or_duplicates()
    {
        for (var i = 1; i <= 23; i++)
            await _jake.AddCommentAsync(_taskId, $"c{i}");

        var first = await _jake.GetPageAsync(_taskId);
        var second = await _jake.GetPageAsync(_taskId, first.NextCursor);
        var third = await _jake.GetPageAsync(_taskId, second.NextCursor);

        Assert.Multiple(() =>
        {
            Assert.That(first.Items.Select(c => c.Body), Is.EqualTo(Enumerable.Range(14, 10).Select(i => $"c{i}")),
                "newest page, oldest first");
            Assert.That(second.Items.Select(c => c.Body), Is.EqualTo(Enumerable.Range(4, 10).Select(i => $"c{i}")));
            Assert.That(third.Items.Select(c => c.Body), Is.EqualTo(Enumerable.Range(1, 3).Select(i => $"c{i}")));
            Assert.That(third.NextCursor, Is.Null);
        });
    }

    [Test]
    public async Task Invalid_cursor_is_rejected()
    {
        Assert.That((await _jake.GetCommentsAsync(_taskId, "not-a-cursor")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // --- Edit ---

    [Test]
    public async Task Author_edits_and_the_comment_is_marked_edited()
    {
        var comment = await _jake.AddCommentAsync(_taskId, "draft");

        var response = await _jake.EditCommentAsync(_taskId, comment.Id, "final", comment.RowVersion);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var edited = (await response.Content.ReadFromJsonAsync<CommentDto>())!;
        Assert.Multiple(() =>
        {
            Assert.That(edited.Body, Is.EqualTo("final"));
            Assert.That(edited.EditedAtUtc, Is.Not.Null);
            Assert.That(edited.RowVersion, Is.Not.EqualTo(comment.RowVersion));
        });
    }

    [Test]
    public async Task Edit_with_a_stale_row_version_is_a_conflict()
    {
        var comment = await _jake.AddCommentAsync(_taskId, "v1");
        // Tab 1 saves first...
        Assert.That((await _jake.EditCommentAsync(_taskId, comment.Id, "v2", comment.RowVersion)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // ...tab 2 still has the old rowVersion.
        var stale = await _jake.EditCommentAsync(_taskId, comment.Id, "v3", comment.RowVersion);

        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await _jake.GetPageAsync(_taskId)).Items.Single().Body, Is.EqualTo("v2"));
    }

    [Test]
    public async Task Only_the_author_can_edit_not_teammates_or_admin()
    {
        var comment = await _jake.AddCommentAsync(_taskId, "mine");

        Assert.That((await _olivia.EditCommentAsync(_taskId, comment.Id, "x", comment.RowVersion)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await _admin.EditCommentAsync(_taskId, comment.Id, "x", comment.RowVersion)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Edit_without_row_version_is_rejected()
    {
        var comment = await _jake.AddCommentAsync(_taskId, "mine");

        Assert.That((await _jake.EditCommentAsync(_taskId, comment.Id, "x", "")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // --- Delete ---

    [Test]
    public async Task Delete_leaves_a_placeholder_and_keeps_the_text_for_audit()
    {
        var comment = await _jake.AddCommentAsync(_taskId, "sensitive");

        var response = await _jake.DeleteCommentAsync(_taskId, comment.Id, comment.RowVersion);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var placeholder = (await _olivia.GetPageAsync(_taskId)).Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(placeholder.IsDeleted, Is.True);
            Assert.That(placeholder.Body, Is.Null);
            Assert.That(placeholder.CanDelete, Is.False);
        });

        var stored = await TestApi.QueryDbAsync(db => db.TaskComments.SingleAsync(c => c.Id == comment.Id));
        Assert.That(stored.Body, Is.EqualTo("sensitive"));
        Assert.That(stored.DeletedByUserId, Is.EqualTo(comment.AuthorId));
    }

    [Test]
    public async Task Teammate_cannot_delete_but_admin_can()
    {
        var comment = await _jake.AddCommentAsync(_taskId, "mine");

        Assert.That((await _olivia.DeleteCommentAsync(_taskId, comment.Id, comment.RowVersion)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await _admin.DeleteCommentAsync(_taskId, comment.Id, comment.RowVersion)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
    }

    [Test]
    public async Task Deleting_twice_succeeds_and_editing_a_deleted_comment_is_not_found()
    {
        var comment = await _jake.AddCommentAsync(_taskId, "mine");
        await _jake.DeleteCommentAsync(_taskId, comment.Id, comment.RowVersion);

        Assert.That((await _jake.DeleteCommentAsync(_taskId, comment.Id, comment.RowVersion)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await _jake.EditCommentAsync(_taskId, comment.Id, "x", comment.RowVersion)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Delete_with_a_stale_row_version_is_a_conflict()
    {
        var comment = await _jake.AddCommentAsync(_taskId, "v1");
        await _jake.EditCommentAsync(_taskId, comment.Id, "v2", comment.RowVersion);

        Assert.That((await _jake.DeleteCommentAsync(_taskId, comment.Id, comment.RowVersion)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    // --- Counts and task deletion ---

    [Test]
    public async Task Task_details_and_board_count_only_non_deleted_comments()
    {
        await _jake.AddCommentAsync(_taskId, "one");
        var two = await _jake.AddCommentAsync(_taskId, "two");
        await _jake.DeleteCommentAsync(_taskId, two.Id, two.RowVersion);

        var task = await _jake.GetJsonAsync($"/api/Tasks/{_taskId}");
        var board = await _jake.GetJsonAsync($"/api/Sprints/{Seed.MainTeamSprint}/board");
        var card = board.GetProperty("toDo").EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == _taskId);

        Assert.That(task.GetProperty("commentCount").GetInt32(), Is.EqualTo(1));
        Assert.That(card.GetProperty("commentCount").GetInt32(), Is.EqualTo(1));
    }

    [Test]
    public async Task Adding_a_comment_does_not_change_the_task_updated_date()
    {
        await _jake.AddCommentAsync(_taskId, "hi");

        var task = await _jake.GetJsonAsync($"/api/Tasks/{_taskId}");

        Assert.That(task.GetProperty("updatedAtUtc").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public async Task Deleting_a_task_deletes_its_comments()
    {
        await _jake.AddCommentAsync(_taskId, "one");
        await _jake.AddCommentAsync(_taskId, "two");

        var response = await _jake.Http.DeleteAsync($"/api/Tasks/{_taskId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var rows = await TestApi.QueryDbAsync(db => db.TaskComments.CountAsync(c => c.TaskId == _taskId));
        Assert.That(rows, Is.EqualTo(0));
    }
}

[TestFixture]
public class UiSettingsTests
{
    [Test]
    public async Task Settings_require_login_and_return_the_comment_limits()
    {
        Assert.That((await ApiClient.Anonymous().Http.GetAsync("/api/settings/ui")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        var settings = await (await ApiClient.As(Seed.Olivia)).GetJsonAsync("/api/settings/ui");

        Assert.That(settings.GetProperty("comments").GetProperty("maxLength").GetInt32(), Is.EqualTo(2000));
        Assert.That(settings.GetProperty("comments").GetProperty("pageSize").GetInt32(), Is.EqualTo(10));
    }
}
