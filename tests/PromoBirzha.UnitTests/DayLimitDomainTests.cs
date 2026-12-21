using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.UnitTests;

/// <summary>«Реклам в день» на конкретные дни: вместо числа из прайса.</summary>
public sealed class DayLimitDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 13);
    private static readonly Currency Uzs = Currency.UZS;

    private static (BloggerProfile Profile, BloggerChannel Channel) ProfileWithTwoPostsADay()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var channel = profile.AddChannel(Platform.Telegram, "tashkent_food", ChannelStats.Create(10_000, 3_000, 30, 20).Value, "PB-AAAAAA", Now).Value;
        var price = Money.Create(100_000_000, Uzs);
        Assert.True(profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Post, price, null, null, null, DailyLimit: 2)], Uzs, _ => true, Now).IsSuccess);
        return (profile, channel);
    }

    [Fact]
    public void Special_day_overrides_the_price_and_resets_back()
    {
        var (profile, channel) = ProfileWithTwoPostsADay();
        var newYearsEve = new DateOnly(2026, 12, 31);

        Assert.True(profile.SetDayLimit(channel.Id, AdFormat.Post, [newYearsEve], 1, Today, Now).IsSuccess);
        Assert.Equal(1, profile.DailyLimitOn(channel.Id, AdFormat.Post, newYearsEve));
        Assert.Equal(2, profile.DailyLimitOn(channel.Id, AdFormat.Post, newYearsEve.AddDays(-1)));

        // Повторно на тот же день — заменяется, а не дублируется.
        Assert.True(profile.SetDayLimit(channel.Id, AdFormat.Post, [newYearsEve], 3, Today, Now).IsSuccess);
        Assert.Equal(3, Assert.Single(profile.DayLimits).Limit);

        // null или число из прайса — день возвращается к прайсу.
        Assert.True(profile.SetDayLimit(channel.Id, AdFormat.Post, [newYearsEve], 2, Today, Now).IsSuccess);
        Assert.Empty(profile.DayLimits);
        Assert.True(profile.SetDayLimit(channel.Id, AdFormat.Post, [newYearsEve], 1, Today, Now).IsSuccess);
        Assert.True(profile.SetDayLimit(channel.Id, AdFormat.Post, [newYearsEve], null, Today, Now).IsSuccess);
        Assert.Empty(profile.DayLimits);
    }

    [Fact]
    public void Day_limit_needs_a_price_a_sane_number_and_days_ahead()
    {
        var (profile, channel) = ProfileWithTwoPostsADay();

        Assert.Equal("day_limit.no_price", profile.SetDayLimit(channel.Id, AdFormat.Story, [Today], 1, Today, Now).Error.Code);
        Assert.Equal("day_limit.invalid", profile.SetDayLimit(channel.Id, AdFormat.Post, [Today], 0, Today, Now).Error.Code);
        Assert.Equal("day_limit.invalid", profile.SetDayLimit(channel.Id, AdFormat.Post, [Today], ChannelPrice.MaxDailyLimit + 1, Today, Now).Error.Code);
        Assert.Equal("day_limit.days_invalid", profile.SetDayLimit(channel.Id, AdFormat.Post, [Today.AddDays(-1)], 1, Today, Now).Error.Code);
        Assert.Equal("day_limit.days_invalid", profile.SetDayLimit(channel.Id, AdFormat.Post, [], 1, Today, Now).Error.Code);
        Assert.Equal(ProfileErrors.ChannelNotFound, profile.SetDayLimit(Guid.NewGuid(), AdFormat.Post, [Today], 1, Today, Now).Error);
    }

    [Fact]
    public void Price_change_and_channel_removal_drop_stale_special_days()
    {
        var (profile, channel) = ProfileWithTwoPostsADay();
        var day = Today.AddDays(3);
        Assert.True(profile.SetDayLimit(channel.Id, AdFormat.Post, [day], 1, Today, Now).IsSuccess);

        // Новое число в прайсе совпало с особым днём — особый день больше не нужен.
        var price = Money.Create(100_000_000, Uzs);
        Assert.True(profile.ReplacePrices(channel.Id, [new PriceDraft(AdFormat.Post, price, null, null, null, DailyLimit: 1)], Uzs, _ => true, Now).IsSuccess);
        Assert.Empty(profile.DayLimits);

        Assert.True(profile.SetDayLimit(channel.Id, AdFormat.Post, [day], 3, Today, Now).IsSuccess);
        Assert.Single(profile.DayLimits);
        Assert.True(profile.RemoveChannel(channel.Id, Now).IsSuccess);
        Assert.Empty(profile.DayLimits);
    }
}
