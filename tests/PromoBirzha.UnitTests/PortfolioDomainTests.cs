using PromoBirzha.Domain.Profiles;

namespace PromoBirzha.UnitTests;

/// <summary>Портфолио и языки контента (ADR 0029).</summary>
public sealed class PortfolioDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("https://t.me/tashkent_food/1520", Platform.Telegram)]
    [InlineData("https://www.instagram.com/reel/C1abcDEF/", Platform.Instagram)]
    [InlineData("https://vm.tiktok.com/ZMabc123/", Platform.TikTok)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", Platform.YouTube)]
    public void Link_to_a_publication_tells_the_platform(string url, Platform platform)
    {
        var item = PortfolioItem.Create(Guid.NewGuid(), url, "Обзор кофейни", 45_000, Now);

        Assert.True(item.IsSuccess);
        Assert.Equal(platform, item.Value.Platform);
        Assert.False(item.Value.FromDeal);
    }

    [Theory]
    [InlineData("http://t.me/tashkent_food/1520")]
    [InlineData("https://example.com/post/1")]
    [InlineData("https://t.me.evil.com/x")]
    [InlineData("")]
    public void Only_https_links_to_the_four_platforms(string url) =>
        Assert.Equal(ProfileErrors.PortfolioUrlInvalid, PortfolioItem.Create(Guid.NewGuid(), url, "Обзор", null, Now).Error);

    [Fact]
    public void Caption_and_views_are_checked()
    {
        Assert.Equal(ProfileErrors.PortfolioCaptionInvalid, PortfolioItem.Create(Guid.NewGuid(), "https://t.me/a_channel/1", new string('x', 301), null, Now).Error);
        Assert.Equal(string.Empty, PortfolioItem.Create(Guid.NewGuid(), "https://t.me/a_channel/1", " ", null, Now).Value.Caption);
        Assert.Equal(ProfileErrors.PortfolioViewsInvalid, PortfolioItem.Create(Guid.NewGuid(), "https://t.me/a_channel/1", "Обзор", -1, Now).Error);
    }

    [Fact]
    public void Work_from_a_deal_keeps_the_order_and_needs_no_comment()
    {
        var orderId = Guid.NewGuid();
        var item = PortfolioItem.FromOrder(Guid.NewGuid(), orderId, "https://t.me/a_channel/7", Platform.Telegram, new DateOnly(2026, 12, 10), null, Now).Value;

        Assert.True(item.FromDeal);
        Assert.Equal(orderId, item.OrderId);
        Assert.Equal(string.Empty, item.Caption);
        Assert.Equal(new DateOnly(2026, 12, 10), item.DealOn);
    }

    [Fact]
    public void Languages_are_known_and_without_repeats()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);

        Assert.True(profile.SetLanguages([ContentLanguage.Uzbek, ContentLanguage.Russian], Now).IsSuccess);
        Assert.Equal(new[] { ContentLanguage.Uzbek, ContentLanguage.Russian }, profile.Languages);
        Assert.True(profile.SetLanguages([ContentLanguage.Uzbek, ContentLanguage.Uzbek], Now).IsFailure);
        Assert.True(profile.SetLanguages([(ContentLanguage)9], Now).IsFailure);
        Assert.True(profile.SetLanguages([], Now).IsSuccess);
        Assert.Empty(profile.Languages);
    }
}
