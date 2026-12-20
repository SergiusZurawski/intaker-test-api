using Microsoft.Extensions.Options;
using Moq;
using TaskTrackingSystem.Application.Common.Interfaces;
using TaskTrackingSystem.Application.Common.Options;
using TaskTrackingSystem.Domain.Entities;

namespace TaskTrackingSystem.UnitTests.Comments;

/// <summary>Builders shared by the comment tests.</summary>
internal static class CommentTestData
{
    public static readonly Guid TaskId = Guid.Parse("d0000000-0000-0000-0000-000000000001");
    public static readonly Guid TeamId = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    public static readonly Guid AuthorId = Guid.Parse("b0000000-0000-0000-0000-000000000001");
    public static readonly Guid OtherUserId = Guid.Parse("b0000000-0000-0000-0000-000000000002");
    public static readonly Guid AdminId = Guid.Parse("b0000000-0000-0000-0000-000000000099");

    /// <summary>A valid 8-byte rowversion, base64 encoded, as the API returns it.</summary>
    public const string RowVersion = "AAAAAAAAB9E=";
    public static readonly byte[] RowVersionBytes = Convert.FromBase64String(RowVersion);

    public static User User(Guid id, string first = "Jake", string last = "Morrison") =>
        new() { Id = id, FirstName = first, LastName = last, Email = $"{id:N}@test.local" };

    public static SprintTask Task(Guid? teamId = null) => new()
    {
        Id = TaskId,
        Title = "Integrate payments",
        Sprint = new Sprint { Id = Guid.NewGuid(), Name = "Sprint 1", TeamId = teamId ?? TeamId }
    };

    public static TaskComment Comment(
        Guid? authorId = null,
        string body = "Looks good",
        DateTime? createdAtUtc = null,
        bool deleted = false,
        Guid? clientRequestId = null,
        Guid? taskId = null)
    {
        var author = authorId ?? AuthorId;
        return new TaskComment
        {
            Id = Guid.NewGuid(),
            TaskId = taskId ?? TaskId,
            AuthorId = author,
            Author = User(author),
            Body = body,
            CreatedAtUtc = createdAtUtc ?? new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Unspecified),
            IsDeleted = deleted,
            ClientRequestId = clientRequestId,
            RowVersion = RowVersionBytes
        };
    }

    public static Mock<ICurrentUserService> CurrentUser(Guid userId, bool isAdmin = false, Guid? teamId = null)
    {
        var mock = new Mock<ICurrentUserService>();
        mock.SetupGet(u => u.UserId).Returns(userId);
        mock.SetupGet(u => u.IsAdmin).Returns(isAdmin);
        mock.Setup(u => u.GetTeamIdAsync(It.IsAny<CancellationToken>())).ReturnsAsync(teamId);
        return mock;
    }

    public static IOptions<CommentsOptions> Options(int maxLength = 2000, int pageSize = 10) =>
        Microsoft.Extensions.Options.Options.Create(new CommentsOptions { MaxLength = maxLength, PageSize = pageSize });
}
