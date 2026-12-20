using TaskTrackingSystem.Application.Common.Options;
using TaskTrackingSystem.Application.Features.Comments;
using TaskTrackingSystem.Application.Features.Comments.Commands.CreateComment;
using TaskTrackingSystem.Application.Features.Comments.Commands.DeleteComment;
using TaskTrackingSystem.Application.Features.Comments.Commands.UpdateComment;
using TaskTrackingSystem.Application.Features.Comments.Queries.GetTaskComments;
using static TaskTrackingSystem.UnitTests.Comments.CommentTestData;

namespace TaskTrackingSystem.UnitTests.Comments;

[TestFixture]
public class CommentValidationTests
{
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    public void Create_rejects_empty_text(string? body)
    {
        var result = new CreateCommentCommandValidator(Options()).Validate(new CreateCommentCommand(TaskId, body!, null));
        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void Create_uses_the_configured_max_length_after_trimming()
    {
        var validator = new CreateCommentCommandValidator(Options(maxLength: 5));

        Assert.That(validator.Validate(new CreateCommentCommand(TaskId, "  12345  ", null)).IsValid, Is.True);
        Assert.That(validator.Validate(new CreateCommentCommand(TaskId, "123456", null)).IsValid, Is.False);
    }

    [Test]
    public void Create_rejects_an_empty_guid_idempotency_key()
    {
        var result = new CreateCommentCommandValidator(Options()).Validate(new CreateCommentCommand(TaskId, "hi", Guid.Empty));
        Assert.That(result.IsValid, Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not-base64!")]
    [TestCase("AAAA")] // 3 bytes, a rowversion is 8
    public void Edit_and_delete_require_a_valid_row_version(string? rowVersion)
    {
        Assert.That(new UpdateCommentCommandValidator(Options())
            .Validate(new UpdateCommentCommand(TaskId, Guid.NewGuid(), "hi", rowVersion!)).IsValid, Is.False);
        Assert.That(new DeleteCommentCommandValidator()
            .Validate(new DeleteCommentCommand(TaskId, Guid.NewGuid(), rowVersion!)).IsValid, Is.False);
    }

    [Test]
    public void Row_version_token_round_trips()
    {
        Assert.That(RowVersionToken.TryParse(RowVersion, out var bytes), Is.True);
        Assert.That(bytes, Is.EqualTo(RowVersionBytes));
    }

    [Test]
    public void Cursor_round_trips_and_is_url_safe()
    {
        var original = new CommentCursor(new DateTime(2026, 12, 18, 10, 30, 15, 123, DateTimeKind.Utc), Guid.NewGuid());

        var encoded = original.Encode();

        Assert.That(encoded, Does.Not.Contain("+").And.Not.Contain("/").And.Not.Contain("="));
        Assert.That(CommentCursor.TryDecode(encoded, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(original));
    }

    [TestCase("garbage")]
    [TestCase("MTIzX25vdGFndWlk")] // "123_notaguid"
    [TestCase("LTFfMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDA")] // negative ticks
    [TestCase("OTk5OTk5OTk5OTk5OTk5OTk5OTlfMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDA")] // ticks overflow
    public void Invalid_cursor_is_rejected(string cursor)
    {
        Assert.That(CommentCursor.TryDecode(cursor, out _), Is.False);
        Assert.That(new GetTaskCommentsQueryValidator().Validate(new GetTaskCommentsQuery(TaskId, cursor)).IsValid, Is.False);
    }

    [TestCase(0, 10, false)]
    [TestCase(1, 10, true)]
    [TestCase(2000, 10, true)]
    [TestCase(2001, 10, false)] // larger than the DB column
    [TestCase(2000, 0, false)]
    [TestCase(2000, 100, true)]
    [TestCase(2000, 101, false)]
    public void Options_are_validated_at_startup(int maxLength, int pageSize, bool valid)
    {
        var result = new CommentsOptionsValidator().Validate(null, new CommentsOptions { MaxLength = maxLength, PageSize = pageSize });
        Assert.That(result.Succeeded, Is.EqualTo(valid));
    }
}
