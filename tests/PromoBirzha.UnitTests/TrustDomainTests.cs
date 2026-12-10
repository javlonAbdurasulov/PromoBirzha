using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Reviews;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.UnitTests;

/// <summary>Споры, переписка и отзывы на уровне домена — без базы.</summary>
public sealed class TrustDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 9);

    private static Order Published()
    {
        var order = Order.Place(
            new OrderDraft(
                Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Kofe Lab",
                Guid.CreateVersion7(), Guid.CreateVersion7(), "Дилноза", Guid.CreateVersion7(),
                Platform.Telegram, "dilnoza_eats", AdFormat.Post, Money.Create(120_000_000, Currency.UZS),
                0, 24, 7, 12_000_00, Day, "Расскажите о сезонном меню."),
            Now,
            Now.AddHours(48));
        Assert.True(order.Accept(Now.AddHours(1)).IsSuccess);
        Assert.True(order.MarkPublished("https://t.me/x/1", Day, TimeSpan.FromHours(72), Now.AddDays(4)).IsSuccess);
        return order;
    }

    [Fact]
    public void Dispute_stops_the_auto_payment_and_keeps_the_order_open()
    {
        var order = Published();

        Assert.True(order.OpenDispute("Пост удалили через час после выхода.", Now.AddDays(5)).IsSuccess);

        Assert.Equal(OrderStatus.Disputed, order.Status);
        Assert.Null(order.AutoCompleteAt);
        Assert.True(order.IsOpen);
        Assert.Equal(OrderErrors.WrongStatus, order.OpenDispute("Ещё раз.", Now.AddDays(5)).Error);
        Assert.Equal(OrderErrors.WrongStatus, order.Complete(Now.AddDays(6), automatic: true).Error);
    }

    [Fact]
    public void Dispute_is_closed_once_the_check_time_is_over()
    {
        var order = Published();

        var late = order.OpenDispute("Поздно спохватились.", order.AutoCompleteAt!.Value);

        Assert.Equal(OrderErrors.DisputeWindowClosed, late.Error);
        Assert.Equal(OrderStatus.Published, order.Status);
    }

    [Theory]
    [InlineData(true, OrderStatus.Completed)]
    [InlineData(false, OrderStatus.Refunded)]
    public void Moderator_decides_who_gets_the_money(bool forBlogger, OrderStatus expected)
    {
        var order = Published();
        var staff = Guid.CreateVersion7();
        Assert.Equal(OrderErrors.NotDisputed, order.Resolve(forBlogger, "Решение.", staff, Now).Error);
        order.OpenDispute("Не по задаче.", Now.AddDays(5));

        Assert.True(order.Resolve(forBlogger, "Пост соответствует задаче.", staff, Now.AddDays(6)).IsSuccess);

        Assert.Equal(expected, order.Status);
        Assert.Equal(staff, order.ResolvedBy);
        Assert.Equal(Now.AddDays(6), order.ClosedAt);
        Assert.False(order.IsOpen);
    }

    [Fact]
    public void Review_only_for_a_completed_order_within_thirty_days()
    {
        var order = Published();
        Assert.Equal(ReviewErrors.OrderNotCompleted, Review.Write(order, OrderSide.Company, 5, null, Now).Error);

        var closedAt = Now.AddDays(6);
        Assert.True(order.Complete(closedAt, automatic: false).IsSuccess);

        var review = Review.Write(order, OrderSide.Company, 5, "  Всё вовремя.  ", closedAt.AddDays(1));
        Assert.True(review.IsSuccess);
        Assert.Equal("Всё вовремя.", review.Value.Text);
        Assert.Equal(order.BloggerProfileId, review.Value.TargetProfileId);
        Assert.Equal("Kofe Lab", review.Value.AuthorName);

        var aboutCompany = Review.Write(order, OrderSide.Blogger, 4, "   ", closedAt.AddDays(1));
        Assert.Null(aboutCompany.Value.Text);
        Assert.Equal(order.CompanyProfileId, aboutCompany.Value.TargetProfileId);
        Assert.Equal("@" + order.Handle, aboutCompany.Value.AuthorName);

        Assert.Equal(ReviewErrors.WindowClosed, Review.Write(order, OrderSide.Company, 5, null, closedAt.AddDays(Review.WindowDays + 1)).Error);
        Assert.Equal("review.rating_invalid", Review.Write(order, OrderSide.Company, 6, null, closedAt).Error.Code);
        Assert.Equal("review.text_too_long", Review.Write(order, OrderSide.Company, 3, new string('а', Review.MaxTextLength + 1), closedAt).Error.Code);
    }

    [Fact]
    public void Refunded_order_gets_no_reviews()
    {
        var order = Published();
        order.OpenDispute("Не по задаче.", Now.AddDays(5));
        order.Resolve(false, "Пост не по задаче, деньги возвращены.", Guid.CreateVersion7(), Now.AddDays(6));

        Assert.Equal(ReviewErrors.OrderNotCompleted, Review.Write(order, OrderSide.Company, 1, null, Now.AddDays(7)).Error);
    }
}
