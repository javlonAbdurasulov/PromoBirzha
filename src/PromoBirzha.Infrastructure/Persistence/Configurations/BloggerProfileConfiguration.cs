using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class BloggerProfileConfiguration : IEntityTypeConfiguration<BloggerProfile>
{
    public void Configure(EntityTypeBuilder<BloggerProfile> builder)
    {
        builder.ToTable("blogger_profiles");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.HasOne<User>().WithOne().HasForeignKey<BloggerProfile>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => p.UserId).IsUnique();

        builder.Property(p => p.DisplayName).HasMaxLength(BloggerProfile.DisplayNameMaxLength).IsRequired();
        builder.Property(p => p.Niche).HasMaxLength(BloggerProfile.NicheMaxLength).IsRequired();
        builder.Property(p => p.City).HasMaxLength(BloggerProfile.CityMaxLength);
        builder.Property(p => p.About).HasMaxLength(BloggerProfile.AboutMaxLength);
        builder.Property(p => p.Phone).HasMaxLength(13);

        // Тематики из общего списка (ADR 0026) — массив text[] с именами членов enum, как и другие перечисления.
        // Каталог ищет «содержит тематику» (@>), для этого GIN-индекс по массиву.
        var topics = builder.PrimitiveCollection(p => p.Topics);
        topics.IsRequired().HasDefaultValueSql("'{}'");
        topics.ElementType().HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(p => p.Topics).HasMethod("gin").HasDatabaseName("ix_blogger_profiles_topics");

        // xmin: PostgreSQL меняет его при каждом обновлении строки — оптимистическая блокировка без своего столбца.
        builder.Property(p => p.Version).IsRowVersion();

        builder.HasMany(p => p.Channels).WithOne().HasForeignKey(c => c.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Channels).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(p => p.Availability).WithOne().HasForeignKey(a => a.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Availability).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Ignore(p => p.HasVerifiedChannel);
        builder.Ignore(p => p.MainChannel);

        // Основной аккаунт без внешнего ключа: удаление площадки сбрасывает его в домене (RemoveChannel).
        builder.Property(p => p.PrimaryChannelId);

        // Фото и обложка — проверенные файлы; удалили файл — профиль остаётся без фото, а не падает.
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(p => p.AvatarFileId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(p => p.CoverFileId).OnDelete(DeleteBehavior.SetNull);

        // Поиск в каталоге: ILIKE '%…%' по имени и заголовку профиля использует GIN-индекс на триграммах.
        builder.HasIndex(p => p.DisplayName)
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops")
            .HasDatabaseName("ix_blogger_profiles_display_name_trgm");
        builder.HasIndex(p => p.Niche)
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops")
            .HasDatabaseName("ix_blogger_profiles_niche_trgm");
    }
}

internal sealed class BloggerChannelConfiguration : IEntityTypeConfiguration<BloggerChannel>
{
    public void Configure(EntityTypeBuilder<BloggerChannel> builder)
    {
        builder.ToTable("blogger_channels");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.Platform).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(c => c.Handle).HasMaxLength(64).IsRequired();
        builder.Property(c => c.StatsVerification).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(c => c.OwnershipStatus).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(c => c.OwnershipCode).HasMaxLength(16).IsRequired();
        builder.Property(c => c.OwnershipRejectReason).HasMaxLength(BloggerChannel.MaxRejectReasonLength);

        builder.HasIndex(c => c.ProfileId);
        builder.HasIndex(c => c.OwnershipStatus);

        // Каталог всегда ищет по одной площадке.
        builder.HasIndex(c => c.Platform).HasDatabaseName("ix_blogger_channels_platform");
        builder.HasIndex(c => c.Handle)
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops")
            .HasDatabaseName("ix_blogger_channels_handle_trgm");

        // Один аккаунт площадки может быть подтверждён только у одного блогера:
        // чужой канал можно «добавить», но не получить на него отметку.
        builder.HasIndex(c => new { c.Platform, c.Handle })
            .IsUnique()
            .HasFilter("\"OwnershipStatus\" = 'Verified'")
            .HasDatabaseName("ux_blogger_channels_verified_handle");

        builder.HasMany(c => c.Prices).WithOne().HasForeignKey(p => p.ChannelId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Prices).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Ignore(c => c.Url);
        builder.Ignore(c => c.IsOwnershipVerified);
    }
}

internal sealed class ChannelPriceConfiguration : IEntityTypeConfiguration<ChannelPrice>
{
    public void Configure(EntityTypeBuilder<ChannelPrice> builder)
    {
        builder.ToTable("channel_prices");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.Format).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(p => p.CurrencyCode).HasMaxLength(3).IsRequired();
        builder.Property(p => p.Note).HasMaxLength(ChannelPrice.MaxNoteLength);

        // Цены до ADR 0023 получают одно место в день — как было, когда заказ занимал весь день.
        builder.Property(p => p.DailyLimit).HasDefaultValue(1);
        builder.HasIndex(p => new { p.ChannelId, p.Format }).IsUnique();

        builder.Ignore(p => p.Price);
        builder.Ignore(p => p.Cash);
        builder.Ignore(p => p.OnlineMinor);
    }
}

internal sealed class AvailabilityIntervalConfiguration : IEntityTypeConfiguration<AvailabilityInterval>
{
    public void Configure(EntityTypeBuilder<AvailabilityInterval> builder)
    {
        builder.ToTable("availability_intervals");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.HasIndex(a => new { a.ProfileId, a.From });
        builder.ToTable(table => table.HasCheckConstraint("ck_availability_order", "\"To\" >= \"From\""));
    }
}

internal sealed class CompanyProfileConfiguration : IEntityTypeConfiguration<CompanyProfile>
{
    public void Configure(EntityTypeBuilder<CompanyProfile> builder)
    {
        builder.ToTable("company_profiles");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.HasOne<User>().WithOne().HasForeignKey<CompanyProfile>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => p.UserId).IsUnique();

        builder.Property(p => p.Name).HasMaxLength(CompanyProfile.NameMaxLength).IsRequired();
        builder.Property(p => p.Industry).HasMaxLength(CompanyProfile.IndustryMaxLength).IsRequired();
        builder.Property(p => p.Website).HasMaxLength(CompanyProfile.WebsiteMaxLength);
        builder.Property(p => p.City).HasMaxLength(CompanyProfile.CityMaxLength);
        builder.Property(p => p.About).HasMaxLength(CompanyProfile.AboutMaxLength);
        builder.Property(p => p.TypicalBudgetCurrency).HasMaxLength(3);
        builder.Property(p => p.LegalName).HasMaxLength(CompanyProfile.LegalNameMaxLength);
        builder.Property(p => p.Tin).HasMaxLength(CompanyProfile.TinLength);
        builder.Property(p => p.Phone).HasMaxLength(13);
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(p => p.LogoFileId).OnDelete(DeleteBehavior.SetNull);
        builder.Property(p => p.Version).IsRowVersion();

        builder.Ignore(p => p.TypicalBudget);
    }
}
