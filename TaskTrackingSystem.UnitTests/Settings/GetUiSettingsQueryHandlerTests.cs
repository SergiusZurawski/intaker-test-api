using TaskTrackingSystem.Application.Features.Settings.Queries.GetUiSettings;
using static TaskTrackingSystem.UnitTests.Comments.CommentTestData;

namespace TaskTrackingSystem.UnitTests.Settings;

[TestFixture]
public class GetUiSettingsQueryHandlerTests
{
    [Test]
    public async Task Returns_the_configured_comment_limits()
    {
        var settings = await new GetUiSettingsQueryHandler(Options(maxLength: 500, pageSize: 20))
            .Handle(new GetUiSettingsQuery(), default);

        Assert.That(settings.Comments.MaxLength, Is.EqualTo(500));
        Assert.That(settings.Comments.PageSize, Is.EqualTo(20));
    }
}
