using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.UnitTests;

public sealed class ProfileDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 4);

    private static ChannelStats Stats() => ChannelStats.Create(48_000, 12_000, 30, 18).Value;

    [Theory]
    [InlineData(Platform.Telegram, "https://t.me/Tashkent_Food", "tashkent_food")]
    [InlineData(Platform.Telegram, "@tashkent_food", "tashkent_food")]
    [InlineData(Platform.Instagram, "https://www.instagram.com/foodie.uz/?hl=ru", "foodie.uz")]
    [InlineData(Platform.TikTok, "tiktok.com/@foodie_uz", "foodie_uz")]
    [InlineData(Platform.YouTube, "https://www.youtube.com/@Food-Tashkent", "food-tashkent")]
    [InlineData(Platform.Telegram, "Tashkent_Food", "tashkent_food")]
    [InlineData(Platform.Telegram, "https://t.me/s/tashkent_food", "tashkent_food")]
    [InlineData(Platform.Telegram, "\u200Bt.me/tashkent_food\u200E", "tashkent_food")]
    [InlineData(Platform.Instagram, "https://instagram.com/foodie.uz?igsh=MTd3", "foodie.uz")]
    [InlineData(Platform.YouTube, "https://www.youtube.com/c/FoodTashkent/videos", "foodtashkent")]
    public void Handle_is_extracted_from_link_or_name(Platform platform, string input, string expected)
    {
        Assert.Equal(expected, PlatformRules.NormalizeHandle(platform, input));
    }

    [Theory]
    [InlineData(Platform.Telegram, "https://instagram.com/foodie")]
    [InlineData(Platform.Telegram, "abc")]
    [InlineData(Platform.Instagram, "javascript:alert(1)")]
    [InlineData(Platform.Instagram, "two words")]
    [InlineData(Platform.Instagram, "")]
    [InlineData(Platform.YouTube, "https://www.youtube.com/channel/UC1234567890")]
    public void Foreign_or_malformed_handle_is_rejected(Platform platform, string input)
    {
        Assert.Null(PlatformRules.NormalizeHandle(platform, input));
        Assert.NotNull(PlatformRules.DescribeHandleProblem(platform, input));
    }

    [Theory]
    [InlineData(Platform.Telegram, "https://instagram.com/foodie", "Это ссылка не на Telegram")]
    [InlineData(Platform.Telegram, "Tashkent food", "не бывает пробелов")]
    [InlineData(Platform.Telegram, "food", "от 5 до 32")]
    [InlineData(Platform.YouTube, "https://www.youtube.com/channel/UC1234567890", "youtube.com/@имя")]
    public void Wrong_handle_gets_a_specific_explanation(Platform platform, string input, string expected)
    {
        Assert.Contains(expected, PlatformRules.DescribeHandleProblem(platform, input));
        Assert.Null(PlatformRules.DescribeHandleProblem(Platform.Telegram, "@tashkent_food"));
    }

    [Fact]
    public void Views_need_period_and_post_count()
    {
        Assert.True(ChannelStats.Create(1000, 500, null, null).IsFailure);
        Assert.True(ChannelStats.Create(1000, 500, 45, 10).IsFailure);
        Assert.True(ChannelStats.Create(1000, null, null, null).IsSuccess);
        Assert.True(ChannelStats.Create(-1, null, null, null).IsFailure);
    }

    [Fact]
    public void Adjacent_ranges_merge_and_overlaps_fail()
    {
        var merged = BloggerProfile.NormalizeRanges(
            [new DateRange(Today.AddDays(5), Today.AddDays(6)), new DateRange(Today, Today.AddDays(4))],
            Today);

        Assert.True(merged.IsSuccess);
        Assert.Equal(new[] { new DateRange(Today, Today.AddDays(6)) }, merged.Value);

        var overlap = BloggerProfile.NormalizeRanges(
            [new DateRange(Today, Today.AddDays(4)), new DateRange(Today.AddDays(4), Today.AddDays(6))],
            Today);
        Assert.Equal("availability.overlap", overlap.Error.Code);
    }

    [Fact]
    public void Ranges_must_be_ordered_and_within_horizon()
    {
        Assert.Equal("availability.reversed", BloggerProfile.NormalizeRanges([new DateRange(Today.AddDays(2), Today)], Today).Error.Code);
        Assert.Equal("availability.in_past", BloggerProfile.NormalizeRanges([new DateRange(Today.AddDays(-1), Today)], Today).Error.Code);
        Assert.Equal(
            "availability.too_far",
            BloggerProfile.NormalizeRanges([new DateRange(Today, Today.AddDays(BloggerProfile.AvailabilityHorizonDays + 1))], Today).Error.Code);
    }

    [Fact]
    public void Replacing_calendar_keeps_history_and_rewrites_future()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.Telegram, "tashkent_food", Stats(), "PB-AAAAAA", Now).Value;
        profile.ReplaceAvailability([channel.Id], [new DateRange(Today, Today.AddDays(1))], Today, Now);

        var tomorrow = Today.AddDays(1);
        profile.ReplaceAvailability([channel.Id], [new DateRange(tomorrow.AddDays(3), tomorrow.AddDays(3))], tomorrow, Now);

        Assert.Collection(
            profile.Availability.OrderBy(a => a.From),
            interval => Assert.Equal(tomorrow.AddDays(3), interval.From));
    }

    [Fact]
    public void Each_channel_has_its_own_free_days_and_empty_list_means_all_channels()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var telegram = profile.AddChannel(Platform.Telegram, "tashkent_food", Stats(), "PB-AAAAAA", Now).Value;
        var instagram = profile.AddChannel(Platform.Instagram, "tashkent.food", Stats(), "PB-BBBBBB", Now).Value;
        var day = Today.AddDays(3);

        Assert.True(profile.ReplaceAvailability([instagram.Id], [new DateRange(day, day.AddDays(2))], Today, Now).IsSuccess);
        Assert.True(profile.IsFreeOn(instagram.Id, day));
        Assert.False(profile.IsFreeOn(telegram.Id, day));

        // «Применить ко всем»: пустой список — все площадки получают те же дни.
        Assert.True(profile.ReplaceAvailability([], [new DateRange(day.AddDays(10), day.AddDays(10))], Today, Now).IsSuccess);
        Assert.True(profile.IsFreeOn(telegram.Id, day.AddDays(10)));
        Assert.True(profile.IsFreeOn(instagram.Id, day.AddDays(10)));
        Assert.False(profile.IsFreeOn(instagram.Id, day));

        // Дни, когда свободна хоть одна площадка, — склеенными периодами.
        Assert.True(profile.ReplaceAvailability([telegram.Id], [new DateRange(day, day.AddDays(1))], Today, Now).IsSuccess);
        Assert.Equal(
            new[] { new DateRange(day, day.AddDays(1)), new DateRange(day.AddDays(10), day.AddDays(10)) },
            profile.UpcomingAvailabilityOfAnyChannel(Today));

        Assert.Equal(ProfileErrors.ChannelNotFound, profile.ReplaceAvailability([Guid.NewGuid()], [], Today, Now).Error);
        Assert.True(profile.RemoveChannel(instagram.Id, Now).IsSuccess);
        Assert.DoesNotContain(profile.Availability, a => a.ChannelId == instagram.Id);
    }

    [Fact]
    public void Free_days_need_a_channel()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        Assert.Equal(
            ProfileErrors.AvailabilityNeedsChannel,
            profile.ReplaceAvailability([], [new DateRange(Today.AddDays(1), Today.AddDays(2))], Today, Now).Error);
        Assert.True(profile.ReplaceAvailability([], [], Today, Now).IsSuccess);
    }

    [Fact]
    public void Price_list_follows_platform_formats_market_and_currency()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.TikTok, "foodie_uz", Stats(), "PB-AAAAAA", Now).Value;
        var price = Money.Create(100_000_00, Currency.UZS);

        Assert.Equal(
            "price.format_not_supported",
            profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Story, price, null, null, null)], Currency.UZS, _ => true, Now).Error.Code);
        Assert.Equal(
            "price.platform_blocked",
            profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Video, price, null, null, null)], Currency.UZS, _ => false, Now).Error.Code);
        Assert.Equal(
            "price.duplicate_format",
            profile.ReplacePrices(
                channel.Id,
                [new PriceDraft(AdFormat.Video, price, null, null, null), new PriceDraft(AdFormat.Video, price, null, null, null)],
                Currency.UZS,
                _ => true,
                Now).Error.Code);

        Assert.True(profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Video, price, 0, 7, "Без удаления 7 дней")], Currency.UZS, _ => true, Now).IsSuccess);
        Assert.Equal(price, Assert.Single(channel.Prices).Price);
    }

    [Fact]
    public void Part_of_the_price_can_be_taken_in_cash_but_not_all_of_it()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.Telegram, "foodie_uz", Stats(), "PB-AAAAAA", Now).Value;
        var price = Money.Create(10_000_000_00, Currency.UZS);

        Assert.True(profile.ReplacePrices(
            channel.Id, [new PriceDraft(AdFormat.Post, price, null, null, null, Money.Create(4_000_000_00, Currency.UZS))], Currency.UZS, _ => true, Now).IsSuccess);
        var saved = Assert.Single(channel.Prices);
        Assert.Equal(4_000_000_00, saved.CashMinor);
        Assert.Equal(6_000_000_00, saved.OnlineMinor);

        // 0 наличными — то же, что без наличных.
        Assert.True(profile.ReplacePrices(
            channel.Id, [new PriceDraft(AdFormat.Post, price, null, null, null, Money.Zero(Currency.UZS))], Currency.UZS, _ => true, Now).IsSuccess);
        Assert.Null(Assert.Single(channel.Prices).CashMinor);

        foreach (var cash in new[] { price, Money.Create(-1, Currency.UZS) })
        {
            Assert.Equal(
                "price.cash_part_invalid",
                profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Post, price, null, null, null, cash)], Currency.UZS, _ => true, Now).Error.Code);
        }
    }

    [Fact]
    public void Each_format_sets_how_many_ads_a_day_it_takes()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.Instagram, "foodie_uz", Stats(), "PB-AAAAAA", Now).Value;
        var price = Money.Create(100_000_00, Currency.UZS);

        Assert.True(profile.ReplacePrices(
            channel.Id,
            [new PriceDraft(AdFormat.Post, price, null, null, null), new PriceDraft(AdFormat.Story, price, null, null, null, null, 3)],
            Currency.UZS,
            _ => true,
            Now).IsSuccess);
        Assert.Equal(1, channel.Prices.Single(p => p.Format == AdFormat.Post).DailyLimit);
        Assert.Equal(3, channel.Prices.Single(p => p.Format == AdFormat.Story).DailyLimit);

        foreach (var limit in new[] { 0, ChannelPrice.MaxDailyLimit + 1 })
        {
            Assert.Equal(
                "price.daily_limit_invalid",
                profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Post, price, null, null, null, null, limit)], Currency.UZS, _ => true, Now).Error.Code);
        }
    }

    [Fact]
    public void Zero_days_means_the_post_is_never_deleted()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.Telegram, "foodie_uz", Stats(), "PB-AAAAAA", Now).Value;
        var price = Money.Create(100_000_00, Currency.UZS);

        Assert.True(profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Post, price, 0, 0, null)], Currency.UZS, _ => true, Now).IsSuccess);
        Assert.Equal(0, Assert.Single(channel.Prices).KeepDays);
        Assert.Equal(
            "price.terms_invalid",
            profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Post, price, 0, -1, null)], Currency.UZS, _ => true, Now).Error.Code);
    }

    [Fact]
    public void New_handle_restarts_ownership_check_and_new_numbers_are_declared_again()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.Telegram, "tashkent_food", Stats(), "PB-AAAAAA", Now).Value;
        profile.RequestOwnershipCheck(channel.Id, Now);
        channel.ApproveOwnership(Guid.NewGuid(), Now);
        Assert.True(profile.HasVerifiedChannel);

        profile.UpdateChannel(channel.Id, "another_channel", Stats(), "PB-BBBBBB", Now);

        Assert.Equal(OwnershipStatus.Unverified, channel.OwnershipStatus);
        Assert.Equal("PB-BBBBBB", channel.OwnershipCode);
        Assert.False(profile.HasVerifiedChannel);
        Assert.Equal(StatsVerification.Declared, channel.StatsVerification);
    }

    [Fact]
    public void Confirming_numbers_moves_only_the_date_and_keeps_the_check_level()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.Telegram, "tashkent_food", Stats(), "PB-AAAAAA", Now).Value;
        channel.ConfirmStatsByScreenshots(Stats(), Now);
        var later = Now.AddDays(40);

        var confirmed = profile.ConfirmStatsActual(channel.Id, later);

        Assert.True(confirmed.IsSuccess);
        Assert.Equal(later, channel.StatsUpdatedAt);
        Assert.Equal(48_000, channel.Subscribers);
        Assert.Equal(StatsVerification.Screenshots, channel.StatsVerification);
        Assert.Equal("channel.not_found", profile.ConfirmStatsActual(Guid.NewGuid(), later).Error.Code);
    }

    [Fact]
    public void Same_account_cannot_be_added_twice_to_one_profile()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        profile.AddChannel(Platform.Telegram, "tashkent_food", Stats(), "PB-AAAAAA", Now);

        var duplicate = profile.AddChannel(Platform.Telegram, "tashkent_food", Stats(), "PB-BBBBBB", Now);

        Assert.Equal("channel.duplicate", duplicate.Error.Code);
    }

    [Fact]
    public void Reject_needs_a_reason()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.Telegram, "tashkent_food", Stats(), "PB-AAAAAA", Now).Value;
        profile.RequestOwnershipCheck(channel.Id, Now);

        Assert.True(channel.RejectOwnership(Guid.NewGuid(), "  ", Now).IsFailure);
        Assert.True(channel.RejectOwnership(Guid.NewGuid(), "Кода нет в описании", Now).IsSuccess);
        Assert.Equal(OwnershipStatus.Rejected, channel.OwnershipStatus);
    }

    [Fact]
    public void Anonymized_profile_has_no_name_prices_or_free_days_but_keeps_channels()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        profile.UpdateDetails("Дилноза", "Еда", "Ташкент", "О себе", Now);
        var channel = profile.AddChannel(Platform.TikTok, "foodie_uz", Stats(), "PB-AAAAAA", Now).Value;
        var price = Money.Create(100_000_00, Currency.UZS);
        Assert.True(profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Video, price, null, null, null)], Currency.UZS, _ => true, Now).IsSuccess);
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        Assert.True(profile.ReplaceAvailability([channel.Id], [new DateRange(today.AddDays(1), today.AddDays(5))], today, Now).IsSuccess);

        profile.Anonymize(Now);

        Assert.Equal(BloggerProfile.DeletedName, profile.DisplayName);
        Assert.Null(profile.City);
        Assert.Null(profile.About);
        Assert.Empty(profile.Availability);
        Assert.Empty(Assert.Single(profile.Channels).Prices);
    }

    [Fact]
    public void Topics_are_one_to_three_known_without_repeats()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);

        Assert.True(profile.SetTopics([BloggerTopic.Food, BloggerTopic.Travel, BloggerTopic.Food], Now).IsSuccess);
        Assert.Equal(new[] { BloggerTopic.Food, BloggerTopic.Travel }, profile.Topics);

        Assert.Equal(ProfileErrors.TopicsInvalid.Code, profile.SetTopics([], Now).Error.Code);
        Assert.Equal(ProfileErrors.TopicsInvalid.Code, profile.SetTopics([BloggerTopic.Food, BloggerTopic.Tech, BloggerTopic.Auto, BloggerTopic.Pets], Now).Error.Code);
        Assert.Equal(ProfileErrors.TopicsInvalid.Code, profile.SetTopics([(BloggerTopic)99], Now).Error.Code);

        // Неудачная попытка прежний выбор не трогает; удаление аккаунта стирает.
        Assert.Equal(new[] { BloggerTopic.Food, BloggerTopic.Travel }, profile.Topics);
        profile.Anonymize(Now);
        Assert.Empty(profile.Topics);
    }
}
