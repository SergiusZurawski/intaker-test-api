using Moq;
using TaskTrackingSystem.Application.Common.Exceptions;
using TaskTrackingSystem.Application.Common.Security;
using TaskTrackingSystem.Application.Features.Comments.Commands.CreateComment;
using TaskTrackingSystem.Domain.Entities;
using TaskTrackingSystem.Domain.Repositories;
using static TaskTrackingSystem.UnitTests.Comments.CommentTestData;

namespace TaskTrackingSystem.UnitTests.Comments;

[TestFixture]
public class CreateCommentCommandHandlerTests
{
    private Mock<ITaskAccessGuard> _guard = null!;
    private Mock<ITaskCommentRepository> _comments = null!;
    private Mock<IUserRepository> _users = null!;
    private Mock<IUnitOfWork> _unitOfWork = null!;
    private CreateCommentCommandHandler _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _guard = new Mock<ITaskAccessGuard>();
        _guard.Setup(g => g.GetAccessibleTaskAsync(TaskId, It.IsAny<CancellationToken>())).ReturnsAsync(Task());

        _comments = new Mock<ITaskCommentRepository>();
        _users = new Mock<IUserRepository>();
        _users.Setup(u => u.GetByIdAsync(AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync(User(AuthorId));
        _unitOfWork = new Mock<IUnitOfWork>();

        _handler = new CreateCommentCommandHandler(
            _guard.Object, _comments.Object, _users.Object, _unitOfWork.Object, CurrentUser(AuthorId).Object);
    }

    [Test]
    public async Task Saves_a_trimmed_comment_by_the_current_user()
    {
        TaskComment? added = null;
        _comments.Setup(c => c.AddAsync(It.IsAny<TaskComment>(), It.IsAny<CancellationToken>()))
            .Callback<TaskComment, CancellationToken>((c, _) => added = c);

        var dto = await _handler.Handle(new CreateCommentCommand(TaskId, "  PR is up  ", null), default);

        Assert.That(added, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(added!.Body, Is.EqualTo("PR is up"));
            Assert.That(added.AuthorId, Is.EqualTo(AuthorId));
            Assert.That(added.TaskId, Is.EqualTo(TaskId));
            Assert.That(dto.Body, Is.EqualTo("PR is up"));
            Assert.That(dto.AuthorName, Is.EqualTo("Jake Morrison"));
            Assert.That(dto.CanEdit, Is.True);
            Assert.That(dto.CanDelete, Is.True);
        });
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public void No_access_to_the_task_means_nothing_is_saved()
    {
        _guard.Setup(g => g.GetAccessibleTaskAsync(TaskId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotFoundException(nameof(SprintTask), TaskId));

        Assert.ThrowsAsync<NotFoundException>(() =>
            _handler.Handle(new CreateCommentCommand(TaskId, "hi", null), default));

        _comments.Verify(c => c.AddAsync(It.IsAny<TaskComment>(), It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Replayed_idempotency_key_returns_the_original_comment_without_saving()
    {
        var key = Guid.NewGuid();
        var original = Comment(body: "first try", clientRequestId: key);
        _comments.Setup(c => c.GetByClientRequestIdAsync(AuthorId, key, It.IsAny<CancellationToken>())).ReturnsAsync(original);

        var dto = await _handler.Handle(new CreateCommentCommand(TaskId, "first try", key), default);

        Assert.That(dto.Id, Is.EqualTo(original.Id));
        _comments.Verify(c => c.AddAsync(It.IsAny<TaskComment>(), It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public void Idempotency_key_already_used_on_another_task_is_a_validation_error()
    {
        var key = Guid.NewGuid();
        _comments.Setup(c => c.GetByClientRequestIdAsync(AuthorId, key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Comment(clientRequestId: key, taskId: Guid.NewGuid()));

        var ex = Assert.ThrowsAsync<ValidationException>(() =>
            _handler.Handle(new CreateCommentCommand(TaskId, "hi", key), default));

        Assert.That(ex!.Errors.Keys, Does.Contain(nameof(CreateCommentCommand.ClientRequestId)));
    }

    [Test]
    public async Task Lost_race_on_the_same_key_returns_the_winning_comment()
    {
        // Both requests passed the replay check; the other one inserted first and ours hits the unique index.
        var key = Guid.NewGuid();
        var winner = Comment(body: "hi", clientRequestId: key);
        _comments.SetupSequence(c => c.GetByClientRequestIdAsync(AuthorId, key, It.IsAny<CancellationToken>()))
            .ReturnsAsync((TaskComment?)null) // replay check
            .ReturnsAsync(winner);            // after the unique violation
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintException(new Exception("duplicate")));

        var dto = await _handler.Handle(new CreateCommentCommand(TaskId, "hi", key), default);

        Assert.That(dto.Id, Is.EqualTo(winner.Id));
    }

    [Test]
    public void Unique_violation_without_an_idempotency_key_is_not_swallowed()
    {
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintException(new Exception("duplicate")));

        Assert.ThrowsAsync<UniqueConstraintException>(() =>
            _handler.Handle(new CreateCommentCommand(TaskId, "hi", null), default));
    }
}
