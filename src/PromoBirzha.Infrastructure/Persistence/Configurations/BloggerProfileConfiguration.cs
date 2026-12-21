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
        builder.Property(p => p.Audience).HasMaxLength(BloggerProfile.StoryLongMaxLength);
        builder.Property(p => p.Brands).HasMaxLength(BloggerProfile.StoryShortMaxLength);
        builder.Property(p => p.NotAdvertising).HasMaxLength(BloggerProfile.StoryShortMaxLength);
        builder.Property(p => p.WorkStyle).HasMaxLength(BloggerProfile.StoryLongMaxLength);
        builder.Property(p => p.Phone).HasMaxLength(13);

        // Тематики из общего списка (ADR 0026) — массив text[] с именами членов enum, как и другие перечисления.
        // Каталог ищет «содержит тематику» (@>), для этого GIN-индекс по массиву.
        var topics = builder.PrimitiveCollection(p => p.Topics);
        topics.IsRequired().HasDefaultValueSql("'{}'");
        topics.ElementType().HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(p => p.Topics).HasMethod("gin").HasDatabaseName("ix_blogger_profiles_topics");

        // Языки контента (ADR 0029) — так же, как тематики: массив имён и GIN-индекс для фильтра каталога.
        var languages = builder.PrimitiveCollection(p => p.Languages);
        languages.IsRequired().HasDefaultValueSql("'{}'");
        languages.ElementType().HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(p => p.Languages).HasMethod("gin").HasDatabaseName("ix_blogger_profiles_languages");

        // xmin: PostgreSQL меняет его при каждом обновлении строки — оптимистическая блокировка без своего столбца.
        builder.Property(p => p.Version).IsRowVersion();

        builder.HasMany(p => p.Channels).WithOne().HasForeignKey(c => c.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Channels).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(p => p.Availability).WithOne().HasForeignKey(a => a.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Availability).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(p => p.DayLimits).WithOne().HasForeignKey(l => l.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.DayLimits).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Ignore(p => p.HasVerifiedChannel);
        builder.Ignore(p => p.MainChannel);

        // Основной аккаунт без внешнего ключа: удаление площадки сбрасывает его в домене (RemoveChannel).
        builder.Property(p => p.PrimaryChannelId);

        // Фото и обложка — проверенные файлы; удалили файл — профиль остаётся без фото, а не падает.
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(p => p.AvatarFileId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(p => p.CoverFileId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(p => p.IntroVideoFileId).OnDelete(DeleteBehavior.SetNull);

        // Галерея (ADR 0030) — массив id файлов в порядке показа, без внешних ключей: удалённый файл просто не покажем.
        builder.PrimitiveCollection(p => p.GalleryFileIds).IsRequired().HasDefaultValueSql("'{}'");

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

        // Аудитория (ADR 0030): jsonb и уровень доверия строкой, как у охватов.
        builder.Property(c => c.Audience).AsAudienceJson();
        builder.Property(c => c.AudienceVerification).HasConversion<string>().HasMaxLength(16).IsRequired().HasDefaultValue(StatsVerification.Declared);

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
        builder.Property(p => p.ExampleUrl).HasMaxLength(ChannelPrice.ExampleUrlMaxLength);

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

        // Даты у каждой площадки свои (ADR 0033): каталог ищет свободных по площадке, заказ проверяет день площадки.
        // Внешнего ключа на площадку нет, как и у особых дней: при удалении площадки её даты убирает профиль.
        builder.HasIndex(a => new { a.ChannelId, a.From });
        builder.ToTable(table => table.HasCheckConstraint("ck_availability_order", "\"To\" >= \"From\""));
    }
}

/// <summary>Особое число «реклам в день» на день: один формат площадки — одна строка на день.</summary>
internal sealed class DayLimitConfiguration : IEntityTypeConfiguration<DayLimit>
{
    public void Configure(EntityTypeBuilder<DayLimit> builder)
    {
        builder.ToTable("day_limits");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Format).HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(l => new { l.ChannelId, l.Format, l.Day }).IsUnique();
        builder.HasIndex(l => l.ProfileId);
        builder.ToTable(table => table.HasCheckConstraint("ck_day_limits_limit", $"\"Limit\" BETWEEN 1 AND {ChannelPrice.MaxDailyLimit}"));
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

/// <summary>Портфолио блогера (ADR 0029): отдельная таблица, профиль удалили — работы удаляются вместе с ним.</summary>
internal sealed class PortfolioItemConfiguration : IEntityTypeConfiguration<PortfolioItem>
{
    public void Configure(EntityTypeBuilder<PortfolioItem> builder)
    {
        builder.ToTable("portfolio_items");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.Url).HasMaxLength(PortfolioItem.UrlMaxLength).IsRequired();
        builder.Property(p => p.Platform).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(p => p.Caption).HasMaxLength(PortfolioItem.CaptionMaxLength).IsRequired();
        builder.Ignore(p => p.FromDeal);

        builder.HasOne<BloggerProfile>().WithMany().HasForeignKey(p => p.ProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => new { p.ProfileId, p.CreatedAt });

        builder.HasOne<StoredFile>().WithMany().HasForeignKey(p => p.CoverFileId).OnDelete(DeleteBehavior.SetNull);

        // Одна сделка — одна работа. Заказы не удаляются; если всё же — работа остаётся, без отметки сделки.
        builder.HasOne<Domain.Orders.Order>().WithMany().HasForeignKey(p => p.OrderId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(p => new { p.ProfileId, p.OrderId }).IsUnique().HasFilter("\"OrderId\" IS NOT NULL");
    }
}

