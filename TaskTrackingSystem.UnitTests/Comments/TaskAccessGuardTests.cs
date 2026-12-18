using Moq;
using TaskTrackingSystem.Application.Common.Exceptions;
using TaskTrackingSystem.Application.Common.Security;
using TaskTrackingSystem.Domain.Entities;
using TaskTrackingSystem.Domain.Repositories;
using static TaskTrackingSystem.UnitTests.Comments.CommentTestData;

namespace TaskTrackingSystem.UnitTests.Comments;

[TestFixture]
public class TaskAccessGuardTests
{
    private Mock<ISprintTaskRepository> _tasks = null!;

    [SetUp]
    public void SetUp()
    {
        _tasks = new Mock<ISprintTaskRepository>();
    }

    private TaskAccessGuard Guard(Guid userId, bool isAdmin = false, Guid? teamId = null) =>
        new(_tasks.Object, CurrentUser(userId, isAdmin, teamId).Object);

    private void TaskExists(SprintTask task) =>
        _tasks.Setup(t => t.GetWithSprintAsync(task.Id, It.IsAny<CancellationToken>())).ReturnsAsync(task);

    [Test]
    public async Task Member_of_the_sprint_team_gets_the_task()
    {
        var task = Task();
        TaskExists(task);

        var result = await Guard(AuthorId, teamId: TeamId).GetAccessibleTaskAsync(TaskId);

        Assert.That(result, Is.SameAs(task));
    }

    [Test]
    public async Task Admin_gets_any_task_without_a_team_lookup()
    {
        TaskExists(Task());
        var currentUser = CurrentUser(AdminId, isAdmin: true, teamId: null);

        await new TaskAccessGuard(_tasks.Object, currentUser.Object).GetAccessibleTaskAsync(TaskId);

        currentUser.Verify(u => u.GetTeamIdAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public void Member_of_another_team_gets_not_found_so_the_task_stays_hidden()
    {
        TaskExists(Task());

        Assert.ThrowsAsync<NotFoundException>(() =>
            Guard(OtherUserId, teamId: Guid.NewGuid()).GetAccessibleTaskAsync(TaskId));
    }

    [Test]
    public void User_without_a_team_gets_not_found()
    {
        TaskExists(Task());

        Assert.ThrowsAsync<NotFoundException>(() =>
            Guard(OtherUserId, teamId: null).GetAccessibleTaskAsync(TaskId));
    }

    [Test]
    public void Unknown_task_gets_not_found_even_for_admin()
    {
        _tasks.Setup(t => t.GetWithSprintAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SprintTask?)null);

        Assert.ThrowsAsync<NotFoundException>(() =>
            Guard(AdminId, isAdmin: true).GetAccessibleTaskAsync(TaskId));
    }
}
