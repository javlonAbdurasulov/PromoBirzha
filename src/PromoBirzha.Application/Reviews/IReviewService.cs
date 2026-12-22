using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Reviews;

public interface IReviewService
{
    /// <summary>Отзыв стороны заказа о другой стороне. Только по выполненному заказу, один раз, в течение 30 дней.</summary>
    Task<Result<ReviewResponse>> WriteAsync(Guid userId, Guid orderId, WriteReviewRequest request, CancellationToken cancellationToken);

    /// <summary>Отзывы компаний о блогере, новые сверху.</summary>
    Task<Result<ReviewsPageResponse>> ForBloggerAsync(Guid profileId, int page, CancellationToken cancellationToken);

    /// <summary>Отзывы блогеров о компании, новые сверху.</summary>
    Task<Result<ReviewsPageResponse>> ForCompanyAsync(Guid profileId, int page, CancellationToken cancellationToken);
}
