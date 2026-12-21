using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.UnitTests;

/// <summary>Аудитория (ADR 0030, 0033), галерея и пример к цене (ADR 0030).</summary>
public sealed class ProfileMediaDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
    private static readonly Currency Uzs = Currency.UZS;

    [Fact]
    public void Audience_needs_sensible_shares_in_the_platform_age_groups()
    {
        var instagram = ChannelAudience.Create(Platform.Instagram, 64, [2, 28, 40, 18, 7, 3, 2], [new("Ташкент", 62), new("Самарканд", 9)]);
        Assert.True(instagram.IsSuccess);
        Assert.Equal(new[] { "13–17", "18–24", "25–34", "35–44", "45–54", "55–64", "65+" }, instagram.Value.AgeGroupLabels);
        Assert.True(ChannelAudience.Create(Platform.TikTok, 30, [34, 38, 16, 8, 4], null).IsSuccess);
        Assert.True(ChannelAudience.Create(Platform.YouTube, 50, null, null).IsSuccess);

        Assert.Equal(ProfileErrors.AudienceInvalid, ChannelAudience.Create(Platform.Instagram, 101, null, null).Error);
        Assert.Equal(ProfileErrors.AudienceInvalid, ChannelAudience.Create(Platform.Instagram, null, null, null).Error);
        Assert.Equal(ProfileErrors.AudienceInvalid, ChannelAudience.Create(Platform.Instagram, 50, [3, 31, 40, 18, 8], null).Error);
        Assert.Equal(ProfileErrors.AudienceInvalid, ChannelAudience.Create(Platform.TikTok, 50, [10, 10, 10, 10, 10], null).Error);
        Assert.Equal(ProfileErrors.AudienceInvalid, ChannelAudience.Create(Platform.YouTube, 50, null, [new("Ташкент", 60), new("ташкент", 10)]).Error);
        Assert.Equal(
            ProfileErrors.AudienceInvalid,
            ChannelAudience.Create(Platform.YouTube, 50, null, [new("А", 1), new("Бухара", 1), new("Хива", 1), new("Нукус", 1)]).Error);
    }

    [Fact]
    public void Telegram_audience_is_subscriber_languages_only()
    {
        var languages = ChannelAudience.Create(
            Platform.Telegram,
            null,
            null,
            null,
            [new(AudienceLanguage.Uzbek, 58), new(AudienceLanguage.Russian, 38), new(AudienceLanguage.Other, 4)]);
        Assert.True(languages.IsSuccess);
        Assert.Null(languages.Value.FemalePercent);

        Assert.Equal(ProfileErrors.AudienceTelegramLanguagesOnly, ChannelAudience.Create(Platform.Telegram, 60, null, null).Error);
        Assert.Equal(ProfileErrors.AudienceLanguagesInvalid, ChannelAudience.Create(Platform.Telegram, null, null, null).Error);
        Assert.Equal(
            ProfileErrors.AudienceLanguagesInvalid,
            ChannelAudience.Create(Platform.Telegram, null, null, null, [new(AudienceLanguage.Uzbek, 50), new(AudienceLanguage.Uzbek, 50)]).Error);
        Assert.Equal(
            ProfileErrors.AudienceInvalid,
            ChannelAudience.Create(Platform.Instagram, 50, null, null, [new(AudienceLanguage.Uzbek, 100)]).Error);
    }

    [Fact]
    public void Audience_saved_before_platform_groups_keeps_its_five_groups()
    {
        var legacy = new ChannelAudience(64, [3, 31, 40, 18, 8], []);
        Assert.Equal(ChannelAudience.LegacyAgeGroups, legacy.AgeGroupLabels);
        Assert.Empty(legacy.LanguageShares);
    }

    [Fact]
    public void Approved_stats_review_confirms_the_attached_audience_and_own_edit_resets_it()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.Telegram, "tashkent_food", ChannelStats.Create(10_000, 3_000, 30, 20).Value, "PB-AAAAAA", Now).Value;
        profile.RequestOwnershipCheck(channel.Id, Now);
        channel.ApproveOwnership(Guid.NewGuid(), Now);
        var audience = ChannelAudience.Create(Platform.Telegram, null, null, null, [new(AudienceLanguage.Uzbek, 70), new(AudienceLanguage.Russian, 30)]).Value;

        var review = StatsReview.Submit(channel, profile.UserId, ChannelStats.Create(11_000, 3_500, 30, 20).Value, null, Now).Value;
        review.ClaimAudience(audience);
        Assert.True(review.Approve(channel, review.Claimed, Guid.NewGuid(), Now).IsSuccess);

        Assert.Equal(audience, channel.Audience);
        Assert.Equal(StatsVerification.Screenshots, channel.AudienceVerification);

        channel.SetAudience(ChannelAudience.Create(Platform.Telegram, null, null, null, [new(AudienceLanguage.Uzbek, 100)]).Value, Now);
        Assert.Equal(StatsVerification.Declared, channel.AudienceVerification);
    }

    [Fact]
    public void Gallery_holds_up_to_five_different_files()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var five = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();

        Assert.True(profile.SetGallery(five, Now).IsSuccess);
        Assert.Equal(five, profile.GalleryFileIds);
        Assert.True(profile.SetGallery([.. five, Guid.NewGuid()], Now).IsFailure);
        Assert.True(profile.SetGallery([five[0], five[0]], Now).IsFailure);
    }

    [Fact]
    public void Price_example_is_a_publication_on_the_same_platform()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.Telegram, "tashkent_food", ChannelStats.Create(10_000, 3_000, 30, 20).Value, "PB-AAAAAA", Now).Value;
        var price = Money.Create(100_000_000, Uzs);

        Assert.True(profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Post, price, null, null, null, ExampleUrl: "https://t.me/tashkent_food/15")], Uzs, _ => true, Now).IsSuccess);
        Assert.Equal("https://t.me/tashkent_food/15", channel.Prices.Single().ExampleUrl);

        var foreign = profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Post, price, null, null, null, ExampleUrl: "https://www.instagram.com/p/abc/")], Uzs, _ => true, Now);
        Assert.Equal("price.example_invalid", foreign.Error.Code);
    }
}
