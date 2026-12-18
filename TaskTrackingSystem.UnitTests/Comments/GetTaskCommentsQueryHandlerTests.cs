using Moq;
using TaskTrackingSystem.Application.Common.Security;
using TaskTrackingSystem.Application.Features.Comments;
using TaskTrackingSystem.Application.Features.Comments.Queries.GetTaskComments;
using TaskTrackingSystem.Domain.Entities;
using TaskTrackingSystem.Domain.Repositories;
using static TaskTrackingSystem.UnitTests.Comments.CommentTestData;

namespace TaskTrackingSystem.UnitTests.Comments;

[TestFixture]
public class GetTaskCommentsQueryHandlerTests
{
    private static readonly DateTime T0 = new(2026, 12, 18, 9, 0, 0);

    private Mock<ITaskCommentRepository> _comments = null!;
    private Mock<ITaskAccessGuard> _guard = null!;

    [SetUp]
    public void SetUp()
    {
        _comments = new Mock<ITaskCommentRepository>();
        _guard = new Mock<ITaskAccessGuard>();
        _guard.Setup(g => g.GetAccessibleTaskAsync(TaskId, It.IsAny<CancellationToken>())).ReturnsAsync(Task());
    }

    private GetTaskCommentsQueryHandler Handler(Guid userId, bool isAdmin = false, int pageSize = 3) =>
        new(_guard.Object, _comments.Object, CurrentUser(userId, isAdmin).Object, Options(pageSize: pageSize));

    /// <summary>The repository returns newest first; n comments, one minute apart.</summary>
    private List<TaskComment> RepositoryReturns(int count)
    {
        var newestFirst = Enumerable.Range(0, count)
            .Select(i => Comment(body: $"c{count - i}", createdAtUtc: T0.AddMinutes(count - i)))
            .ToList();
        _comments.Setup(c => c.GetPageAsync(TaskId, It.IsAny<DateTime?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(newestFirst);
        return newestFirst;
    }

    [Test]
    public async Task Asks_for_one_extra_row_and_returns_the_page_oldest_first_with_a_cursor()
    {
        var rows = RepositoryReturns(4); // pageSize 3 + 1 => more exist

        var page = await Handler(AuthorId).Handle(new GetTaskCommentsQuery(TaskId, null), default);

        _comments.Verify(c => c.GetPageAsync(TaskId, null, null, 4, It.IsAny<CancellationToken>()));
        Assert.That(page.Items.Select(i => i.Body), Is.EqualTo(new[] { "c2", "c3", "c4" }));
        Assert.That(CommentCursor.TryDecode(page.NextCursor, out var cursor), Is.True);
        Assert.That(cursor.Id, Is.EqualTo(rows[2].Id), "cursor points at the oldest comment on the page");
    }

    [Test]
    public async Task Last_page_has_no_cursor()
    {
        RepositoryReturns(2);

        var page = await Handler(AuthorId).Handle(new GetTaskCommentsQuery(TaskId, null), default);

        Assert.That(page.Items, Has.Count.EqualTo(2));
        Assert.That(page.NextCursor, Is.Null);
    }

    [Test]
    public async Task Cursor_is_passed_to_the_repository()
    {
        RepositoryReturns(0);
        var id = Guid.NewGuid();
        var before = new CommentCursor(T0, id).Encode();

        await Handler(AuthorId).Handle(new GetTaskCommentsQuery(TaskId, before), default);

        _comments.Verify(c => c.GetPageAsync(TaskId, T0, id, 4, It.IsAny<CancellationToken>()));
    }

    [Test]
    public async Task Deleted_comments_are_placeholders_without_text()
    {
        var deleted = Comment(body: "do not leak", deleted: true);
        deleted.EditedAtUtc = T0;
        _comments.Setup(c => c.GetPageAsync(TaskId, null, null, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TaskComment> { deleted });

        var page = await Handler(AdminId, isAdmin: true).Handle(new GetTaskCommentsQuery(TaskId, null), default);

        var item = page.Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(item.IsDeleted, Is.True);
            Assert.That(item.Body, Is.Null);
            Assert.That(item.EditedAtUtc, Is.Null);
            Assert.That(item.CanEdit, Is.False);
            Assert.That(item.CanDelete, Is.False);
        });
    }

    [TestCase(false, false, false)] // another member: read only
    [TestCase(true, false, true)]   // admin: may delete, never edit
    public async Task Permissions_for_someone_elses_comment(bool isAdmin, bool canEdit, bool canDelete)
    {
        _comments.Setup(c => c.GetPageAsync(TaskId, null, null, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TaskComment> { Comment(authorId: AuthorId) });

        var page = await Handler(OtherUserId, isAdmin).Handle(new GetTaskCommentsQuery(TaskId, null), default);

        Assert.That(page.Items.Single().CanEdit, Is.EqualTo(canEdit));
        Assert.That(page.Items.Single().CanDelete, Is.EqualTo(canDelete));
    }

    [Test]
    public async Task Dates_are_returned_as_utc()
    {
        RepositoryReturns(1); // EF returns Kind=Unspecified

        var page = await Handler(AuthorId).Handle(new GetTaskCommentsQuery(TaskId, null), default);

        Assert.That(page.Items.Single().CreatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
    }
}
