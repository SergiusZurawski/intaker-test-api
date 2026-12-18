using Microsoft.Extensions.Time.Testing;
using Moq;
using TaskTrackingSystem.Application.Common.Exceptions;
using TaskTrackingSystem.Application.Common.Security;
using TaskTrackingSystem.Application.Features.Comments.Commands.DeleteComment;
using TaskTrackingSystem.Application.Features.Comments.Commands.UpdateComment;
using TaskTrackingSystem.Domain.Entities;
using TaskTrackingSystem.Domain.Repositories;
using static TaskTrackingSystem.UnitTests.Comments.CommentTestData;

namespace TaskTrackingSystem.UnitTests.Comments;

public abstract class CommentCommandTestBase
{
    protected static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    protected Mock<ITaskAccessGuard> Guard = null!;
    protected Mock<ITaskCommentRepository> Comments = null!;
    protected Mock<IUnitOfWork> UnitOfWork = null!;
    protected FakeTimeProvider Clock = null!;

    [SetUp]
    public void SetUpBase()
    {
        Guard = new Mock<ITaskAccessGuard>();
        Guard.Setup(g => g.GetAccessibleTaskAsync(TaskId, It.IsAny<CancellationToken>())).ReturnsAsync(Task());
        Comments = new Mock<ITaskCommentRepository>();
        UnitOfWork = new Mock<IUnitOfWork>();
        Clock = new FakeTimeProvider(Now);
    }

    protected TaskComment Existing(TaskComment comment)
    {
        Comments.Setup(c => c.GetForTaskAsync(TaskId, comment.Id, It.IsAny<CancellationToken>())).ReturnsAsync(comment);
        return comment;
    }

    protected void SaveFailsWithConflict() =>
        UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConcurrencyConflictException("changed"));
}

[TestFixture]
public class UpdateCommentCommandHandlerTests : CommentCommandTestBase
{
    private UpdateCommentCommandHandler Handler(Guid userId, bool isAdmin = false) =>
        new(Guard.Object, Comments.Object, UnitOfWork.Object, CurrentUser(userId, isAdmin).Object, Clock);

    [Test]
    public async Task Author_edits_the_text_and_it_is_marked_edited()
    {
        var comment = Existing(Comment(body: "old"));

        var dto = await Handler(AuthorId).Handle(
            new UpdateCommentCommand(TaskId, comment.Id, " new text ", RowVersion), default);

        Assert.Multiple(() =>
        {
            Assert.That(comment.Body, Is.EqualTo("new text"));
            Assert.That(comment.EditedAtUtc, Is.EqualTo(Now.UtcDateTime));
            Assert.That(dto.Body, Is.EqualTo("new text"));
            Assert.That(dto.EditedAtUtc!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
        });
        UnitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task The_client_row_version_is_used_as_the_concurrency_check()
    {
        var comment = Existing(Comment(body: "old"));

        await Handler(AuthorId).Handle(new UpdateCommentCommand(TaskId, comment.Id, "new", RowVersion), default);

        Comments.Verify(c => c.SetExpectedRowVersion(comment, It.Is<byte[]>(b => b.SequenceEqual(RowVersionBytes))), Times.Once);
    }

    [Test]
    public void Stale_row_version_surfaces_as_a_conflict()
    {
        var comment = Existing(Comment(body: "old"));
        SaveFailsWithConflict();

        Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            Handler(AuthorId).Handle(new UpdateCommentCommand(TaskId, comment.Id, "new", RowVersion), default));
    }

    [Test]
    public async Task Same_text_is_a_no_op()
    {
        var comment = Existing(Comment(body: "same"));

        await Handler(AuthorId).Handle(new UpdateCommentCommand(TaskId, comment.Id, "same", RowVersion), default);

        Assert.That(comment.EditedAtUtc, Is.Null);
        UnitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public void Another_user_cannot_edit()
    {
        var comment = Existing(Comment());

        Assert.ThrowsAsync<ForbiddenException>(() =>
            Handler(OtherUserId).Handle(new UpdateCommentCommand(TaskId, comment.Id, "hacked", RowVersion), default));
        Assert.That(comment.Body, Is.EqualTo("Looks good"));
    }

    [Test]
    public void Admin_cannot_edit_someone_elses_comment()
    {
        var comment = Existing(Comment());

        Assert.ThrowsAsync<ForbiddenException>(() =>
            Handler(AdminId, isAdmin: true).Handle(new UpdateCommentCommand(TaskId, comment.Id, "x", RowVersion), default));
    }

    [Test]
    public void Deleted_comment_cannot_be_edited()
    {
        var comment = Existing(Comment(deleted: true));

        Assert.ThrowsAsync<NotFoundException>(() =>
            Handler(AuthorId).Handle(new UpdateCommentCommand(TaskId, comment.Id, "x", RowVersion), default));
    }

    [Test]
    public void Unknown_comment_is_not_found()
    {
        Assert.ThrowsAsync<NotFoundException>(() =>
            Handler(AuthorId).Handle(new UpdateCommentCommand(TaskId, Guid.NewGuid(), "x", RowVersion), default));
    }
}

[TestFixture]
public class DeleteCommentCommandHandlerTests : CommentCommandTestBase
{
    private DeleteCommentCommandHandler Handler(Guid userId, bool isAdmin = false) =>
        new(Guard.Object, Comments.Object, UnitOfWork.Object, CurrentUser(userId, isAdmin).Object, Clock);

    [Test]
    public async Task Author_soft_deletes_and_the_text_is_kept_for_audit()
    {
        var comment = Existing(Comment(body: "secret"));

        await Handler(AuthorId).Handle(new DeleteCommentCommand(TaskId, comment.Id, RowVersion), default);

        Assert.Multiple(() =>
        {
            Assert.That(comment.IsDeleted, Is.True);
            Assert.That(comment.DeletedByUserId, Is.EqualTo(AuthorId));
            Assert.That(comment.DeletedAtUtc, Is.EqualTo(Now.UtcDateTime));
            Assert.That(comment.Body, Is.EqualTo("secret"));
        });
        Comments.Verify(c => c.Remove(It.IsAny<TaskComment>()), Times.Never);
        UnitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Admin_can_delete_someone_elses_comment()
    {
        var comment = Existing(Comment());

        await Handler(AdminId, isAdmin: true).Handle(new DeleteCommentCommand(TaskId, comment.Id, RowVersion), default);

        Assert.That(comment.DeletedByUserId, Is.EqualTo(AdminId));
    }

    [Test]
    public void Another_member_cannot_delete()
    {
        var comment = Existing(Comment());

        Assert.ThrowsAsync<ForbiddenException>(() =>
            Handler(OtherUserId).Handle(new DeleteCommentCommand(TaskId, comment.Id, RowVersion), default));
        Assert.That(comment.IsDeleted, Is.False);
    }

    [Test]
    public async Task Deleting_again_succeeds_without_saving()
    {
        var comment = Existing(Comment(deleted: true));

        await Handler(AuthorId).Handle(new DeleteCommentCommand(TaskId, comment.Id, RowVersion), default);

        UnitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public void Stale_row_version_surfaces_as_a_conflict()
    {
        var comment = Existing(Comment());
        SaveFailsWithConflict();

        Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            Handler(AuthorId).Handle(new DeleteCommentCommand(TaskId, comment.Id, RowVersion), default));
    }
}
