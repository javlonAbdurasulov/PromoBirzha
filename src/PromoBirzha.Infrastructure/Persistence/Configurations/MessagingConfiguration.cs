using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Audit;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Messaging;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Type).HasMaxLength(OutboxMessage.TypeMaxLength).IsRequired();
        builder.Property(m => m.Payload).IsRequired();
        builder.Property(m => m.LastError).HasMaxLength(OutboxMessage.ErrorMaxLength);

        // Публикатор ищет только неотправленные — частичный индекс остаётся маленьким.
        builder.HasIndex(m => new { m.NextAttemptAt, m.CreatedAt }).HasFilter("\"PublishedAt\" IS NULL");
        builder.HasIndex(m => m.PublishedAt).HasFilter("\"PublishedAt\" IS NOT NULL");
    }
}

internal sealed class InboxRecordConfiguration : IEntityTypeConfiguration<InboxRecord>
{
    public void Configure(EntityTypeBuilder<InboxRecord> builder)
    {
        builder.ToTable("inbox_records");
        builder.HasKey(r => new { r.Consumer, r.MessageId });
        builder.Property(r => r.Consumer).HasMaxLength(InboxRecord.ConsumerMaxLength);
        builder.HasIndex(r => r.ProcessedAt);
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).ValueGeneratedNever();
        builder.Property(n => n.Category).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(n => n.Title).HasMaxLength(Notification.TitleMaxLength).IsRequired();
        builder.Property(n => n.Text).HasMaxLength(Notification.TextMaxLength).IsRequired();
        builder.Property(n => n.Link).HasMaxLength(Notification.LinkMaxLength).IsRequired();

        builder.HasOne<User>().WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(n => new { n.UserId, n.CreatedAt });
        builder.HasIndex(n => n.UserId).HasFilter("\"ReadAt\" IS NULL").HasDatabaseName("ix_notifications_unread");

        // Одно событие — одно уведомление, сколько бы раз брокер его ни доставил.
        builder.HasIndex(n => n.SourceId).IsUnique();
    }
}

internal sealed class NotificationSettingsConfiguration : IEntityTypeConfiguration<NotificationSettings>
{
    public void Configure(EntityTypeBuilder<NotificationSettings> builder)
    {
        builder.ToTable("notification_settings");
        builder.HasKey(s => s.UserId);
        builder.HasOne<User>().WithOne().HasForeignKey<NotificationSettings>(s => s.UserId).OnDelete(DeleteBehavior.Cascade);

        // Категория «Профиль» появилась позже: у тех, кто уже сохранял настройки, она включена.
        // Sentinel true: EF не пишет true явно (за него — default базы) и всегда пишет false.
        builder.Property(s => s.EmailProfile).HasDefaultValue(true).HasSentinel(true);
        builder.Property(s => s.TelegramProfile).HasDefaultValue(true).HasSentinel(true);
    }
}

internal sealed class TelegramLinkConfiguration : IEntityTypeConfiguration<TelegramLink>
{
    public void Configure(EntityTypeBuilder<TelegramLink> builder)
    {
        builder.ToTable("telegram_links");
        builder.HasKey(l => l.UserId);
        builder.Property(l => l.Username).HasMaxLength(TelegramLink.UsernameMaxLength);
        builder.HasOne<User>().WithOne().HasForeignKey<TelegramLink>(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(l => l.ChatId).IsUnique();
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("audit_log");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.ActorRole).HasMaxLength(16).IsRequired();
        builder.Property(e => e.Action).HasMaxLength(AuditEntry.ActionMaxLength).IsRequired();
        builder.Property(e => e.TargetType).HasMaxLength(AuditEntry.TargetTypeMaxLength).IsRequired();
        builder.Property(e => e.Details).HasMaxLength(AuditEntry.DetailsMaxLength);
        builder.Property(e => e.IpAddress).HasMaxLength(AuditEntry.IpMaxLength);

        // Без внешнего ключа на пользователя: журнал переживает удаление аккаунта сотрудника.
        builder.HasIndex(e => e.CreatedAt);
        builder.HasIndex(e => new { e.ActorUserId, e.CreatedAt });
        builder.HasIndex(e => new { e.TargetId, e.CreatedAt });
        builder.HasIndex(e => new { e.Action, e.CreatedAt });
    }
}
