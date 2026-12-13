using PromoBirzha.Application.Stats;
using PromoBirzha.Infrastructure.Stats;

namespace PromoBirzha.UnitTests;

/// <summary>Правила значков и уровней (ADR 0028): простые пороги, которые блогер видит в кабинете.</summary>
public sealed class StatsRulesTests
{
    private static BloggerFacts Facts(int deals = 0, int disputes = 0, decimal? rating = null, int reviews = 0, int answered = 0, double? median = null, bool verified = false) =>
        new(deals, disputes, rating, reviews, answered, median, verified);

    private static BadgeResponse Badge(BloggerFacts facts, BadgeCode code) => StatsRules.Badges(facts).Single(b => b.Code == code);

    [Fact]
    public void Deal_badges_show_progress_towards_the_goal()
    {
        var facts = Facts(deals: 4);

        Assert.True(Badge(facts, BadgeCode.FirstDeal).Earned);
        var ten = Badge(facts, BadgeCode.TenDeals);
        Assert.False(ten.Earned);
        Assert.Equal(4, ten.Progress);
        Assert.Equal(10, ten.Goal);
    }

    [Theory]
    [InlineData(5, 0, true)]
    [InlineData(4, 0, false)]
    [InlineData(12, 1, false)]
    public void Reliable_is_five_deals_without_recent_disputes(int deals, int disputes, bool earned) =>
        Assert.Equal(earned, Badge(Facts(deals: deals, disputes: disputes), BadgeCode.Reliable).Earned);

    [Theory]
    [InlineData(3, 360.0, true)]
    [InlineData(3, 361.0, false)]
    [InlineData(2, 10.0, false)]
    public void Fast_responder_needs_three_answers_and_usual_answer_within_six_hours(int answered, double median, bool earned) =>
        Assert.Equal(earned, Badge(Facts(answered: answered, median: median), BadgeCode.FastResponder).Earned);

    [Fact]
    public void Levels_say_what_is_left_for_the_next_one()
    {
        var newcomer = StatsRules.Level(Facts(deals: 1));
        Assert.Equal(LevelCode.Newcomer, newcomer.Code);
        Assert.Equal(LevelCode.Experienced, newcomer.Next);
        Assert.Equal(2, newcomer.DealsToNext);

        var experienced = StatsRules.Level(Facts(deals: 20, rating: 4.4m, reviews: 9));
        Assert.Equal(LevelCode.Experienced, experienced.Code);
        Assert.Equal(LevelCode.Pro, experienced.Next);
        Assert.Equal(0, experienced.DealsToNext);
        Assert.Equal(4.5m, experienced.RatingForNext);

        var pro = StatsRules.Level(Facts(deals: 15, rating: 4.5m, reviews: 5));
        Assert.Equal(LevelCode.Pro, pro.Code);
        Assert.Null(pro.Next);
    }
}
