using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Tasks;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class AdTaskConfiguration : IEntityTypeConfiguration<AdTask>
{
    public void Configure(EntityTypeBuilder<AdTask> builder)
    {
        builder.ToTable("ad_tasks");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Title).HasMaxLength(AdTask.TitleMaxLength).IsRequired();
        builder.Property(t => t.Brief).HasMaxLength(AdTask.BriefMaxLength).IsRequired();
        builder.Property(t => t.Topic).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(t => t.Platform).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(t => t.Format).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(t => t.Currency).HasMaxLength(3).IsRequired();
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(t => t.Version).IsRowVersion();
        builder.Ignore(t => t.Budget);

        builder.HasOne<User>().WithMany().HasForeignKey(t => t.CompanyUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CompanyProfile>().WithMany().HasForeignKey(t => t.CompanyProfileId).OnDelete(DeleteBehavior.Restrict);

        // Повтор того же запроса компании возвращает то же задание.
        builder.HasIndex(t => new { t.CompanyUserId, t.RequestId }).IsUnique();

        // Лента: только открытые, новые сверху. Закрытые индекс не раздувают.
        builder.HasIndex(t => t.CreatedAt).HasFilter("\"Status\" = 'Open'").HasDatabaseName("ix_ad_tasks_open");
    }
}

internal sealed class TaskReplyConfiguration : IEntityTypeConfiguration<TaskReply>
{
    public void Configure(EntityTypeBuilder<TaskReply> builder)
    {
        builder.ToTable("task_replies");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Handle).HasMaxLength(64).IsRequired();
        builder.Property(r => r.Message).HasMaxLength(TaskReply.MessageMaxLength);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(r => r.Version).IsRowVersion();

        builder.HasOne<AdTask>().WithMany().HasForeignKey(r => r.TaskId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(r => r.BloggerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BloggerProfile>().WithMany().HasForeignKey(r => r.BloggerProfileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Order>().WithMany().HasForeignKey(r => r.OrderId).OnDelete(DeleteBehavior.Restrict);

        // Один отклик на задание от блогера.
        builder.HasIndex(r => new { r.TaskId, r.BloggerProfileId }).IsUnique();

        // «Мои отклики» и дневной лимит.
        builder.HasIndex(r => new { r.BloggerUserId, r.CreatedAt });
    }
}
