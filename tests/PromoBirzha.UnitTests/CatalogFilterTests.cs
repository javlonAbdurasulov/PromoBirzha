using PromoBirzha.Application.Catalog;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Catalog;

namespace PromoBirzha.UnitTests;

public sealed class CatalogFilterTests
{
    private static readonly DateOnly Today = new(2026, 12, 5);

    [Fact]
    public void Defaults_are_telegram_post_recommended_first_page()
    {
        var filter = CatalogFilter.Parse(new CatalogQuery(), Today).Value;

        Assert.Equal(Platform.Telegram, filter.Platform);
        Assert.Equal(AdFormat.Post, filter.Format);
        Assert.Equal(CatalogSort.Recommended, filter.Sort);
        Assert.Equal(1, filter.Page);
        Assert.Equal(CatalogFilter.DefaultPageSize, filter.PageSize);
        Assert.Null(filter.FreeFrom);
    }

    [Fact]
    public void Default_format_is_the_first_format_of_the_platform()
    {
        Assert.Equal(AdFormat.Video, CatalogFilter.Parse(new CatalogQuery { Platform = "youTube" }, Today).Value.Format);
        Assert.Equal(AdFormat.Post, CatalogFilter.Parse(new CatalogQuery { Platform = "INSTAGRAM" }, Today).Value.Format);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("instagram,tikTok")]
    [InlineData("vk")]
    public void Platform_must_be_a_name(string platform)
    {
        var result = CatalogFilter.Parse(new CatalogQuery { Platform = platform }, Today);

        Assert.True(result.IsFailure);
        Assert.True(result.Error.FieldErrors!.ContainsKey("platform"));
    }

    [Theory]
    [InlineData("food", BloggerTopic.Food)]
    [InlineData("realEstate", BloggerTopic.RealEstate)]
    [InlineData("CITYNEWS", BloggerTopic.CityNews)]
    public void Topic_is_a_name_from_the_list(string topic, BloggerTopic expected)
    {
        Assert.Equal(expected, CatalogFilter.Parse(new CatalogQuery { Topic = topic }, Today).Value.Topic);
    }

    [Theory]
    [InlineData("4")]
    [InlineData("food,tech")]
    [InlineData("cooking")]
    public void Unknown_topic_is_a_field_error(string topic)
    {
        var result = CatalogFilter.Parse(new CatalogQuery { Topic = topic }, Today);

        Assert.True(result.IsFailure);
        Assert.True(result.Error.FieldErrors!.ContainsKey("topic"));
    }

    [Fact]
    public void Topic_changes_the_cache_key()
    {
        var food = CatalogFilter.Parse(new CatalogQuery { Topic = "food" }, Today).Value;
        var tech = CatalogFilter.Parse(new CatalogQuery { Topic = "tech" }, Today).Value;

        Assert.NotEqual(food.CacheKey(Today), tech.CacheKey(Today));
    }

    [Fact]
    public void Free_dates_are_clamped_to_today_and_one_date_means_one_day()
    {
        var clamped = CatalogFilter.Parse(new CatalogQuery { FreeFrom = "2026-12-01", FreeTo = "2026-12-10" }, Today).Value;
        Assert.Equal(Today, clamped.FreeFrom);
        Assert.Equal(new DateOnly(2026, 12, 10), clamped.FreeTo);

        var single = CatalogFilter.Parse(new CatalogQuery { FreeTo = "2026-12-20" }, Today).Value;
        Assert.Equal(new DateOnly(2026, 12, 20), single.FreeFrom);
        Assert.Equal(new DateOnly(2026, 12, 20), single.FreeTo);
    }

    [Theory]
    [InlineData("2026-12-10", "2026-12-09", "freeTo")]
    [InlineData("2026-11-01", "2026-11-02", "freeTo")]
    [InlineData("2028-01-01", null, "freeFrom")]
    [InlineData("10.12.2026", null, "freeFrom")]
    public void Wrong_free_dates_are_field_errors(string from, string? to, string field)
    {
        var result = CatalogFilter.Parse(new CatalogQuery { FreeFrom = from, FreeTo = to }, Today);

        Assert.True(result.IsFailure);
        Assert.True(result.Error.FieldErrors!.ContainsKey(field));
    }

    [Fact]
    public void All_errors_come_back_at_once()
    {
        var result = CatalogFilter.Parse(
            new CatalogQuery { MinViews = "12 000", MaxPrice = "-1", Page = "0", PageSize = "51", Sort = "cheap", VerifiedOnly = "yes", Q = new string('a', 61) },
            Today);

        Assert.True(result.IsFailure);
        Assert.Equal(
            new[] { "maxPrice", "minViews", "page", "pageSize", "q", "sort", "verifiedOnly" },
            result.Error.FieldErrors!.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("5", "200", true)]
    [InlineData("5", "201", false)]
    [InlineData("20", "50", true)]
    [InlineData("20", "51", false)]
    [InlineData("21", "1", false)]
    public void Page_size_is_at_most_20_and_pages_reach_the_first_thousand_rows(string pageSize, string page, bool valid)
    {
        var result = CatalogFilter.Parse(new CatalogQuery { PageSize = pageSize, Page = page }, Today);

        Assert.Equal(valid, result.IsSuccess);
    }

    [Fact]
    public void Cache_key_ignores_case_of_search_but_not_filters()
    {
        var lower = CatalogFilter.Parse(new CatalogQuery { Q = "кафе", City = "ташкент" }, Today).Value;
        var upper = CatalogFilter.Parse(new CatalogQuery { Q = "КАФЕ", City = "Ташкент" }, Today).Value;
        var cheaper = CatalogFilter.Parse(new CatalogQuery { Q = "кафе", City = "ташкент", MaxPrice = "100" }, Today).Value;

        Assert.Equal(lower.CacheKey(Today), upper.CacheKey(Today));
        Assert.NotEqual(lower.CacheKey(Today), cheaper.CacheKey(Today));
        Assert.NotEqual(lower.CacheKey(Today), lower.CacheKey(Today.AddDays(1)));
    }
}
