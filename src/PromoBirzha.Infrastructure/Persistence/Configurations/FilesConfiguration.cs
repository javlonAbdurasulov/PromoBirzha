using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class StoredFileConfiguration : IEntityTypeConfiguration<StoredFile>
{
    public void Configure(EntityTypeBuilder<StoredFile> builder)
    {
        builder.ToTable("stored_files");
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).ValueGeneratedNever();
        builder.Property(f => f.Purpose).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(f => f.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(f => f.FileName).HasMaxLength(StoredFile.FileNameMaxLength).IsRequired();
        builder.Property(f => f.ContentType).HasMaxLength(StoredFile.ContentTypeMaxLength).IsRequired();
        builder.Property(f => f.Sha256).HasMaxLength(64);
        builder.Property(f => f.RejectReason).HasMaxLength(64);
        builder.Ignore(f => f.IncomingKey);
        builder.Ignore(f => f.StorageKey);

        builder.HasOne<User>().WithMany().HasForeignKey(f => f.OwnerUserId).OnDelete(DeleteBehavior.Cascade);

        // Лимит незавершённых загрузок и уборка — по владельцу и времени.
        builder.HasIndex(f => new { f.OwnerUserId, f.CreatedAt });
        // Вложения сообщения и файлы заявки ищутся по тому, к чему прикреплены.
        builder.HasIndex(f => f.AttachedTo).HasFilter("\"AttachedTo\" IS NOT NULL");
        // Уборщику — только неприкреплённые.
        builder.HasIndex(f => f.CreatedAt).HasFilter("\"AttachedAt\" IS NULL").HasDatabaseName("ix_stored_files_orphans");
    }
}

internal sealed class StatsReviewConfiguration : IEntityTypeConfiguration<StatsReview>
{
    public void Configure(EntityTypeBuilder<StatsReview> builder)
    {
        builder.ToTable("stats_reviews");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(r => r.Note).HasMaxLength(StatsReview.NoteMaxLength);
        builder.Property(r => r.RejectReason).HasMaxLength(StatsReview.ReasonMaxLength);
        builder.Property(r => r.Version).IsRowVersion();
        builder.Ignore(r => r.Claimed);
        builder.Property(r => r.Audience).AsAudienceJson();

        builder.HasOne<BloggerChannel>().WithMany().HasForeignKey(r => r.ChannelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => new { r.ChannelId, r.CreatedAt });

        // Одна заявка на проверке на площадку — держит база, а не только код.
        builder.HasIndex(r => r.ChannelId)
            .IsUnique()
            .HasFilter("\"Status\" = 'Pending'")
            .HasDatabaseName("ux_stats_reviews_pending");
        builder.HasIndex(r => r.CreatedAt).HasFilter("\"Status\" = 'Pending'").HasDatabaseName("ix_stats_reviews_queue");
    }
}
