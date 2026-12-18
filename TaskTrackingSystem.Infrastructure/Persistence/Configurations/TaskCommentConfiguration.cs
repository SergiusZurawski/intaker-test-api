using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskTrackingSystem.Domain.Entities;

namespace TaskTrackingSystem.Infrastructure.Persistence.Configurations;

public class TaskCommentConfiguration : IEntityTypeConfiguration<TaskComment>
{
    public void Configure(EntityTypeBuilder<TaskComment> builder)
    {
        builder.HasKey(c => c.Id);

        builder.Property(c => c.Body)
            .IsRequired()
            .HasMaxLength(TaskComment.BodyMaxLength);

        builder.Property(c => c.RowVersion)
            .IsRowVersion();

        // Comments go away with their task.
        builder.HasOne(c => c.Task)
            .WithMany(t => t.Comments)
            .HasForeignKey(c => c.TaskId)
            .OnDelete(DeleteBehavior.Cascade);

        // A user cannot be deleted while they have comments (no API deletes users today).
        builder.HasOne(c => c.Author)
            .WithMany()
            .HasForeignKey(c => c.AuthorId)
            .OnDelete(DeleteBehavior.NoAction);

        // Serves the thread query: WHERE TaskId = @id ORDER BY CreatedAtUtc DESC, Id DESC.
        builder.HasIndex(c => new { c.TaskId, c.CreatedAtUtc, c.Id });

        // Idempotency: one comment per (author, Idempotency-Key).
        builder.HasIndex(c => new { c.AuthorId, c.ClientRequestId })
            .IsUnique()
            .HasFilter("[ClientRequestId] IS NOT NULL");
    }
}
