namespace PromoBirzha.Application.Reviews;

/// <summary>
/// Доверие из сделок: средняя оценка (одна цифра после запятой), число отзывов и выполненных заказов.
/// Средней нет, пока нет отзывов — фронт пишет «новый на платформе».
/// </summary>
public sealed record TrustResponse(decimal? Rating, int Reviews, int CompletedDeals);

/// <summary>Отзыв по выполненному заказу. <c>authorName</c> — название компании или имя блогера на момент заказа.</summary>
public sealed record ReviewResponse(Guid Id, int Rating, string? Text, string AuthorName, DateTime CreatedAt);

public sealed record ReviewsPageResponse(TrustResponse Trust, IReadOnlyList<ReviewResponse> Items, int Total, int Page, int PageSize);

/// <summary>Оценка от 1 до 5 и текст по желанию (до 1000 символов).</summary>
public sealed record WriteReviewRequest(int Rating, string? Text);
