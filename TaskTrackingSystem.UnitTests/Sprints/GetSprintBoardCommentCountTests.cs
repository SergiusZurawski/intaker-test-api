using Moq;
using TaskTrackingSystem.Application.Features.Sprints.Queries.GetSprintBoard;
using TaskTrackingSystem.Domain.Entities;
using TaskTrackingSystem.Domain.Enums;
using TaskTrackingSystem.Domain.Repositories;

namespace TaskTrackingSystem.UnitTests.Sprints;

[TestFixture]
public class GetSprintBoardCommentCountTests
{
    [Test]
    public async Task Cards_show_comment_counts_from_one_grouped_query()
    {
        var withComments = new SprintTask { Id = Guid.NewGuid(), Title = "A", Status = SprintTaskStatus.ToDo };
        var withoutComments = new SprintTask { Id = Guid.NewGuid(), Title = "B", Status = SprintTaskStatus.Done };
        var sprint = new Sprint { Id = Guid.NewGuid(), Name = "Sprint 1", Tasks = [withComments, withoutComments] };

        var sprints = new Mock<ISprintRepository>();
        sprints.Setup(s => s.GetWithTasksAsync(sprint.Id, It.IsAny<CancellationToken>())).ReturnsAsync(sprint);

        var comments = new Mock<ITaskCommentRepository>();
        comments.Setup(c => c.CountActiveByTaskAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, int> { [withComments.Id] = 3 }); // tasks without comments are absent

        var board = await new GetSprintBoardQueryHandler(sprints.Object, comments.Object)
            .Handle(new GetSprintBoardQuery(sprint.Id), default);

        Assert.That(board.ToDo.Single().CommentCount, Is.EqualTo(3));
        Assert.That(board.Done.Single().CommentCount, Is.EqualTo(0));
        comments.Verify(c => c.CountActiveByTaskAsync(
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2), It.IsAny<CancellationToken>()), Times.Once);
    }
}
