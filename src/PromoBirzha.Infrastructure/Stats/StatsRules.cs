using PromoBirzha.Application.Stats;

namespace PromoBirzha.Infrastructure.Stats;

/// <summary>Что известно о блогере для значков и уровня.</summary>
internal sealed record BloggerFacts(
    int CompletedDeals,
    int RecentDisputes,
    decimal? Rating,
    int Reviews,
    int Answered,
    double? MedianResponseMinutes,
    bool VerifiedAccount);

/// <summary>
/// Правила значков и уровней (ADR 0028). Простые и проверяемые: блогер в кабинете видит, сколько осталось.
/// Никаких «баллов» и формул — только сделки, споры, отзывы и время ответа.
/// </summary>
internal static class StatsRules
{
    public const int ReliableDeals = 5;
    public const int DisputeWindowDays = 180;

    public const int ResponseWindowDays = 90;
    public const int FastAnswered = 3;
    public const int FastMedianMinutes = 6 * 60;

    public const int ExperiencedDeals = 3;
    public const int ProDeals = 15;
    public const decimal ProRating = 4.5m;
    public const int ProReviews = 5;

    public static bool IsReliable(int completedDeals, int recentDisputes) =>
        completedDeals >= ReliableDeals && recentDisputes == 0;

    public static bool IsFastResponder(int answered, double? medianMinutes) =>
        answered >= FastAnswered && medianMinutes is { } median && median <= FastMedianMinutes;

    public static IReadOnlyList<BadgeResponse> Badges(BloggerFacts facts) =>
    [
        ByCount(BadgeCode.FirstDeal, facts.CompletedDeals, 1),
        ByCount(BadgeCode.TenDeals, facts.CompletedDeals, 10),
        ByCount(BadgeCode.FiftyDeals, facts.CompletedDeals, 50),
        new(BadgeCode.Reliable, IsReliable(facts.CompletedDeals, facts.RecentDisputes), Math.Min(facts.CompletedDeals, ReliableDeals), ReliableDeals),
        new(BadgeCode.FastResponder, IsFastResponder(facts.Answered, facts.MedianResponseMinutes), Math.Min(facts.Answered, FastAnswered), FastAnswered),
        new(BadgeCode.VerifiedAccount, facts.VerifiedAccount, null, null),
    ];

    public static LevelResponse Level(BloggerFacts facts)
    {
        var deals = facts.CompletedDeals;
        if (deals >= ProDeals && facts.Reviews >= ProReviews && facts.Rating >= ProRating)
        {
            return new LevelResponse(LevelCode.Pro, deals, facts.Rating, facts.Reviews, null, null, null, null);
        }

        if (deals >= ExperiencedDeals)
        {
            return new LevelResponse(
                LevelCode.Experienced, deals, facts.Rating, facts.Reviews, LevelCode.Pro, Math.Max(0, ProDeals - deals), ProRating, ProReviews);
        }

        return new LevelResponse(LevelCode.Newcomer, deals, facts.Rating, facts.Reviews, LevelCode.Experienced, ExperiencedDeals - deals, null, null);
    }

    private static BadgeResponse ByCount(BadgeCode code, int have, int goal) => new(code, have >= goal, Math.Min(have, goal), goal);
}
