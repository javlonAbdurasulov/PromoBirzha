using PromoBirzha.Domain.Abstractions;
using PromoBirzha.Domain.Orders;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Reviews;

/// <summary>
/// Отзыв по выполненному заказу: компания о блогере или блогер о компании. Один отзыв на сторону заказа.
/// Только после оплаченной сделки — рейтинг без сделок ничего не значит (docs/blogger-info-principles.md).
/// </summary>
public sealed class Review : Entity
{
    public const int MaxTextLength = 1000;
    public const int WindowDays = 30;

    private Review()
    {
    }

    private Review(Order order, OrderSide side, int rating, string? text, DateTimeOffset now)
    {
        OrderId = order.Id;
        Side = side;
        AuthorUserId = side == OrderSide.Company ? order.CompanyUserId : order.BloggerUserId;
        TargetProfileId = side == OrderSide.Company ? order.BloggerProfileId : order.CompanyProfileId;
        // Блогер подписывается аккаунтом, на котором вышла реклама: имя и фамилия видны только в его профиле.
        AuthorName = side == OrderSide.Company ? order.CompanyName : "@" + order.Handle;
        Rating = rating;
        Text = text;
        CreatedAt = now;
    }

    public Guid OrderId { get; private set; }

    /// <summary>Кто пишет: компания — о блогере, блогер — о компании.</summary>
    public OrderSide Side { get; private set; }

    public Guid AuthorUserId { get; private set; }

    /// <summary>Профиль блогера или компании, о котором отзыв.</summary>
    public Guid TargetProfileId { get; private set; }

    public string AuthorName { get; private set; } = string.Empty;

    public int Rating { get; private set; }

    public string? Text { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<Review> Write(Order order, OrderSide side, int rating, string? text, DateTimeOffset now)
    {
        if (side == OrderSide.Staff)
        {
            throw new ArgumentOutOfRangeException(nameof(side));
        }

        if (order.Status != OrderStatus.Completed || order.ClosedAt is null)
        {
            return Result.Failure<Review>(ReviewErrors.OrderNotCompleted);
        }

        if (now > order.ClosedAt.Value.AddDays(WindowDays))
        {
            return Result.Failure<Review>(ReviewErrors.WindowClosed);
        }

        if (rating is < 1 or > 5)
        {
            return Result.Failure<Review>(Error.Validation("review.rating_invalid", "Оценка — от 1 до 5."));
        }

        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (clean is { Length: > MaxTextLength })
        {
            return Result.Failure<Review>(Error.Validation("review.text_too_long", $"Отзыв — не длиннее {MaxTextLength} символов."));
        }

        return Result.Success(new Review(order, side, rating, clean, now));
    }
}

public static class ReviewErrors
{
    public static readonly Error OrderNotCompleted =
        Error.Conflict("review.order_not_completed", "Отзыв можно оставить только по выполненному заказу.");

    public static readonly Error WindowClosed =
        Error.Conflict("review.window_closed", $"Отзыв можно оставить в течение {Review.WindowDays} дней после выполнения заказа.");

    public static readonly Error AlreadyReviewed =
        Error.Conflict("review.already_written", "Вы уже оставили отзыв по этому заказу.");
}
