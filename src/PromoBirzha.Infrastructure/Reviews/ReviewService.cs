using Microsoft.EntityFrameworkCore;
using Npgsql;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Reviews;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Reviews;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Reviews;

internal sealed class ReviewService(AppDbContext db, IOrderRealtime realtime, Notifier notifier, TimeProvider time) : IReviewService
{
    public const int PageSize = 10;

    public async Task<Result<ReviewResponse>> WriteAsync(Guid userId, Guid orderId, WriteReviewRequest request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && (o.CompanyUserId == userId || o.BloggerUserId == userId), cancellationToken);
        if (order is null)
        {
            return Result.Failure<ReviewResponse>(OrderErrors.NotFound);
        }

        var side = order.CompanyUserId == userId ? OrderSide.Company : OrderSide.Blogger;
        if (await db.Reviews.AnyAsync(r => r.OrderId == orderId && r.Side == side, cancellationToken))
        {
            return Result.Failure<ReviewResponse>(ReviewErrors.AlreadyReviewed);
        }

        var review = Review.Write(order, side, request.Rating, request.Text, time.GetUtcNow());
        if (review.IsFailure)
        {
            return Result.Failure<ReviewResponse>(review.Error.Code == "review.rating_invalid"
                ? FieldErrors.Single("rating", review.Error.Message)
                : review.Error.Code == "review.text_too_long" ? FieldErrors.Single("text", review.Error.Message) : review.Error);
        }

        db.Reviews.Add(review.Value);

        // Отзыв видит вторая сторона сделки: о блогере — в его профиле, о компании — на её странице.
        var written = review.Value;
        var recipient = side == OrderSide.Company ? order.BloggerUserId : order.CompanyUserId;
        var quote = string.IsNullOrWhiteSpace(written.Text) ? string.Empty : $"\n«{written.Text}»";
        await notifier.StageAsync(
            recipient,
            NotificationCategory.Profile,
            "Новый отзыв",
            $"{written.AuthorName} оставил(а) отзыв о сделке с вами: {written.Rating} из 5.",
            $"orders/{order.Id}",
            $"Здравствуйте!\n\n{written.AuthorName} оставил(а) отзыв о сделке {order.Platform} @{order.Handle}: {written.Rating} из 5.{quote}",
            order.Id,
            cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Result.Failure<ReviewResponse>(ReviewErrors.AlreadyReviewed);
        }

        await realtime.OrderChangedAsync(order.Id, order.CompanyUserId, order.BloggerUserId, cancellationToken);
        return Result.Success(ToResponse(review.Value));
    }

    public async Task<Result<ReviewsPageResponse>> ForBloggerAsync(Guid profileId, int page, CancellationToken cancellationToken)
    {
        if (!PageIsValid(page))
        {
            return Result.Failure<ReviewsPageResponse>(FieldErrors.Single("page", "Число от 1 до 500."));
        }

        if (!await db.BloggerProfiles.AnyAsync(p => p.Id == profileId, cancellationToken))
        {
            return Result.Failure<ReviewsPageResponse>(ProfileErrors.ProfileNotFound);
        }

        var trust = await TrustQueries.ForBloggerAsync(db, profileId, cancellationToken);
        return await PageAsync(profileId, OrderSide.Company, trust, page, cancellationToken);
    }

    public async Task<Result<ReviewsPageResponse>> ForCompanyAsync(Guid profileId, int page, CancellationToken cancellationToken)
    {
        if (!PageIsValid(page))
        {
            return Result.Failure<ReviewsPageResponse>(FieldErrors.Single("page", "Число от 1 до 500."));
        }

        if (!await db.CompanyProfiles.Active(db).AnyAsync(p => p.Id == profileId, cancellationToken))
        {
            return Result.Failure<ReviewsPageResponse>(ProfileErrors.ProfileNotFound);
        }

        var trust = await TrustQueries.ForCompanyAsync(db, profileId, cancellationToken);
        return await PageAsync(profileId, OrderSide.Blogger, trust, page, cancellationToken);
    }

    private static bool PageIsValid(int page) => page is >= 1 and <= 500;

    private async Task<Result<ReviewsPageResponse>> PageAsync(Guid profileId, OrderSide author, TrustResponse trust, int page, CancellationToken cancellationToken)
    {
        var items = await db.Reviews.AsNoTracking()
            .Where(r => r.TargetProfileId == profileId && r.Side == author)
            .OrderByDescending(r => r.CreatedAt)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);

        return Result.Success(new ReviewsPageResponse(trust, items.Select(ToResponse).ToList(), trust.Reviews, page, PageSize));
    }

    internal static ReviewResponse ToResponse(Review review) =>
        new(review.Id, review.Rating, review.Text, review.AuthorName, review.CreatedAt.UtcDateTime);
}

/// <summary>Доверие из сделок: считается из отзывов и заказов, отдельно не хранится — не может разойтись с ними.</summary>
internal static class TrustQueries
{
    public static async Task<TrustResponse> ForBloggerAsync(AppDbContext db, Guid profileId, CancellationToken cancellationToken)
    {
        var reviews = db.Reviews.Where(r => r.TargetProfileId == profileId && r.Side == OrderSide.Company);
        var count = await reviews.CountAsync(cancellationToken);
        var average = count == 0 ? (double?)null : await reviews.AverageAsync(r => (double)r.Rating, cancellationToken);
        var deals = await db.Orders.CountAsync(o => o.BloggerProfileId == profileId && o.Status == OrderStatus.Completed, cancellationToken);
        return new TrustResponse(Round(average), count, deals);
    }

    public static async Task<TrustResponse> ForCompanyAsync(AppDbContext db, Guid companyProfileId, CancellationToken cancellationToken)
    {
        var reviews = db.Reviews.Where(r => r.TargetProfileId == companyProfileId && r.Side == OrderSide.Blogger);
        var count = await reviews.CountAsync(cancellationToken);
        var average = count == 0 ? (double?)null : await reviews.AverageAsync(r => (double)r.Rating, cancellationToken);
        var deals = await db.Orders.CountAsync(o => o.CompanyProfileId == companyProfileId && o.Status == OrderStatus.Completed, cancellationToken);
        return new TrustResponse(Round(average), count, deals);
    }

    /// <summary>
    /// Доверие сразу к нескольким профилям — для списков, двумя запросами вместо трёх на каждый.
    /// <paramref name="author"/> — кто пишет отзывы: компании о блогерах или блогеры о компаниях.
    /// </summary>
    public static async Task<Dictionary<Guid, TrustResponse>> ForManyAsync(AppDbContext db, IReadOnlyCollection<Guid> profileIds, OrderSide author, CancellationToken cancellationToken)
    {
        var ids = profileIds.Distinct().ToList();
        var reviews = await db.Reviews.AsNoTracking()
            .Where(r => ids.Contains(r.TargetProfileId) && r.Side == author)
            .GroupBy(r => r.TargetProfileId)
            .Select(g => new { Id = g.Key, Count = g.Count(), Average = g.Average(r => (double)r.Rating) })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var completed = db.Orders.AsNoTracking().Where(o => o.Status == OrderStatus.Completed);
        var deals = await (author == OrderSide.Company
                ? completed.Where(o => ids.Contains(o.BloggerProfileId)).GroupBy(o => o.BloggerProfileId)
                : completed.Where(o => ids.Contains(o.CompanyProfileId)).GroupBy(o => o.CompanyProfileId))
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, cancellationToken);
        return ids.ToDictionary(id => id, id =>
        {
            var about = reviews.GetValueOrDefault(id);
            return new TrustResponse(Round(about?.Average), about?.Count ?? 0, deals.GetValueOrDefault(id));
        });
    }

    public static Task<IReadOnlyList<ReviewResponse>> LatestForBloggerAsync(AppDbContext db, Guid profileId, int take, CancellationToken cancellationToken) =>
        LatestAsync(db, profileId, OrderSide.Company, take, cancellationToken);

    public static Task<IReadOnlyList<ReviewResponse>> LatestForCompanyAsync(AppDbContext db, Guid companyProfileId, int take, CancellationToken cancellationToken) =>
        LatestAsync(db, companyProfileId, OrderSide.Blogger, take, cancellationToken);

    private static async Task<IReadOnlyList<ReviewResponse>> LatestAsync(AppDbContext db, Guid profileId, OrderSide author, int take, CancellationToken cancellationToken)
    {
        var items = await db.Reviews.AsNoTracking()
            .Where(r => r.TargetProfileId == profileId && r.Side == author)
            .OrderByDescending(r => r.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);
        return items.Select(ReviewService.ToResponse).ToList();
    }

    /// <summary>Одна цифра после запятой, округление к ближайшему: 4,85 → 4,9.</summary>
    public static decimal? Round(double? average) =>
        average is { } value ? Math.Round((decimal)value, 1, MidpointRounding.AwayFromZero) : null;
}
