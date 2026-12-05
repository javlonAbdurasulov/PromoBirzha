using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class LedgerAccountConfiguration : IEntityTypeConfiguration<LedgerAccount>
{
    public void Configure(EntityTypeBuilder<LedgerAccount> builder)
    {
        builder.ToTable("ledger_accounts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Kind).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(a => a.Currency).HasMaxLength(3).IsRequired();

        // Параллельные списания с одного счёта: второе получит конфликт версии и перечитает остаток.
        builder.Property(a => a.Version).IsRowVersion();

        // Один кошелёк на пользователя, одно эскроу на заказ, по одному системному счёту на валюту.
        builder.HasIndex(a => new { a.Kind, a.OwnerId, a.Currency }).IsUnique().AreNullsDistinct(false);

        // Последняя линия защиты: даже ошибка в коде не уведёт кошелёк в минус.
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_ledger_accounts_non_negative",
            "\"Kind\" = 'External' OR \"Balance\" >= 0"));

        builder.Ignore(a => a.CanGoNegative);
    }
}

internal sealed class LedgerTransactionConfiguration : IEntityTypeConfiguration<LedgerTransaction>
{
    public void Configure(EntityTypeBuilder<LedgerTransaction> builder)
    {
        builder.ToTable("ledger_transactions");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Type).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(t => t.Currency).HasMaxLength(3).IsRequired();
        builder.HasIndex(t => t.OrderId);
        builder.HasIndex(t => t.ReferenceId);

        builder.HasMany(t => t.Entries).WithOne().HasForeignKey(e => e.TransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(t => t.Entries).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("ledger_entries");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.HasOne<LedgerAccount>().WithMany().HasForeignKey(e => e.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.AccountId);
    }
}

internal sealed class TopUpConfiguration : IEntityTypeConfiguration<TopUp>
{
    public void Configure(EntityTypeBuilder<TopUp> builder)
    {
        builder.ToTable("top_ups");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Currency).HasMaxLength(3).IsRequired();
        builder.Property(t => t.Provider).HasMaxLength(20).IsRequired();
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(t => t.ExternalId).HasMaxLength(100);
        builder.Property(t => t.Version).IsRowVersion();

        builder.HasOne<User>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(t => t.UserId);

        // Один платёж провайдера зачисляется один раз.
        builder.HasIndex(t => new { t.Provider, t.ExternalId }).IsUnique().HasFilter("\"ExternalId\" IS NOT NULL");
    }
}

internal sealed class PayoutConfiguration : IEntityTypeConfiguration<Payout>
{
    public void Configure(EntityTypeBuilder<Payout> builder)
    {
        builder.ToTable("payouts");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Currency).HasMaxLength(3).IsRequired();
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(p => p.ProtectedRequisites).HasMaxLength(2000).IsRequired();
        builder.Property(p => p.MaskedRequisites).HasMaxLength(200).IsRequired();
        builder.Property(p => p.BankReference).HasMaxLength(Payout.MaxBankReferenceLength);
        builder.Property(p => p.RejectReason).HasMaxLength(Payout.MaxRejectReasonLength);
        builder.Property(p => p.Version).IsRowVersion();

        builder.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => new { p.UserId, p.RequestId }).IsUnique();
        builder.HasIndex(p => p.Status);
    }
}

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();

        builder.Property(o => o.CompanyName).HasMaxLength(CompanyProfile.NameMaxLength).IsRequired();
        builder.Property(o => o.BloggerName).HasMaxLength(BloggerProfile.DisplayNameMaxLength).IsRequired();
        builder.Property(o => o.Platform).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(o => o.Handle).HasMaxLength(64).IsRequired();
        builder.Property(o => o.Format).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(o => o.Currency).HasMaxLength(3).IsRequired();
        builder.Property(o => o.Brief).HasMaxLength(Order.BriefMaxLength).IsRequired();
        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(o => o.PublicationUrl).HasMaxLength(Order.UrlMaxLength);
        builder.Property(o => o.CloseReason).HasMaxLength(Order.ReasonMaxLength);
        builder.Property(o => o.Version).IsRowVersion();

        builder.HasOne<User>().WithMany().HasForeignKey(o => o.CompanyUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(o => o.BloggerUserId).OnDelete(DeleteBehavior.Restrict);

        // Повтор того же запроса компании возвращает тот же заказ.
        builder.HasIndex(o => new { o.CompanyUserId, o.RequestId }).IsUnique();
        builder.HasIndex(o => o.BloggerUserId);

        // Фоновый обход сроков.
        builder.HasIndex(o => new { o.Status, o.RespondBy });
        builder.HasIndex(o => new { o.Status, o.AutoCompleteAt });

        builder.Ignore(o => o.Price);
        builder.Ignore(o => o.CommissionMinor);
        builder.Ignore(o => o.BloggerPayoutMinor);
        builder.Ignore(o => o.IsOpen);
    }
}
