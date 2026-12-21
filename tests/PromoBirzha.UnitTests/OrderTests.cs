using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.UnitTests;

public sealed class OrderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 9);

    private const long Fee = 12_000_00;

    private static OrderDraft Draft(long priceMinor, long cashMinor, long feeMinor) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Kofe Lab",
        Guid.CreateVersion7(), Guid.CreateVersion7(), "Дилноза", Guid.CreateVersion7(),
        Platform.Telegram, "dilnoza_eats", AdFormat.Post, Money.Create(priceMinor, Currency.UZS),
        cashMinor, 24, 7, feeMinor, Day, "Расскажите о сезонном меню.");

    private static Order NewOrder(long priceMinor = 120_000_000, long cashMinor = 0, long feeMinor = Fee) =>
        Order.Place(Draft(priceMinor, cashMinor, feeMinor), Now, Now.AddHours(48));

    [Fact]
    public void Fixed_fee_is_taken_from_the_blogger_instead_of_a_percent()
    {
        var order = NewOrder(priceMinor: 1_200_000_00);

        Assert.Equal(0, order.CommissionBasisPoints);
        Assert.Equal(0, order.CommissionMinor);
        Assert.Equal(1_200_000_00, order.OnlineMinor);
        Assert.Equal(1_188_000_00, order.BloggerPayoutMinor);
    }

    [Fact]
    public void Cash_part_stays_outside_the_platform()
    {
        var order = NewOrder(priceMinor: 10_000_000_00, cashMinor: 4_000_000_00);

        Assert.Equal(10_000_000_00, order.PriceMinor);
        Assert.Equal(6_000_000_00, order.OnlineMinor);
        Assert.Equal(6_000_000_00 - Fee, order.BloggerPayoutMinor);
    }

    [Fact]
    public void The_online_part_must_be_left_and_must_cover_the_fee()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NewOrder(priceMinor: 1_000_000_00, cashMinor: 1_000_000_00, feeMinor: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => NewOrder(priceMinor: 1_000_000_00, cashMinor: 995_000_00));
        Assert.Throws<ArgumentOutOfRangeException>(() => NewOrder(priceMinor: 1_000_000_00, cashMinor: -1));
        Assert.Equal(0, NewOrder(priceMinor: 1_000_000_00, cashMinor: 988_000_00).BloggerPayoutMinor);
    }

    [Fact]
    public void A_request_holds_no_money_until_the_blogger_accepts()
    {
        var order = NewOrder();

        Assert.True(order.PaymentDue);
        Assert.False(order.MoneyHeld);
        Assert.True(order.Accept(Now.AddHours(1)).IsSuccess);
        Assert.False(order.PaymentDue);
        Assert.True(order.MoneyHeld);
    }

    [Fact]
    public void Accepted_without_money_waits_for_payment_until_the_deadline()
    {
        var order = NewOrder();
        var payBy = Now.AddHours(25);

        Assert.True(order.AcceptAwaitingPayment(Now.AddHours(1), payBy).IsSuccess);
        Assert.Equal(OrderStatus.AwaitingPayment, order.Status);
        Assert.True(order.IsOpen);
        Assert.False(order.MoneyHeld);
        Assert.Equal(OrderErrors.WrongStatus, order.Expire(Now.AddHours(2)).Error);
        Assert.Equal(OrderErrors.PaymentTimeOver, order.Pay(payBy).Error);

        Assert.True(order.Pay(Now.AddHours(2)).IsSuccess);
        Assert.Equal(OrderStatus.Accepted, order.Status);
        Assert.Null(order.PayBy);
        Assert.True(order.MoneyHeld);
    }

    [Fact]
    public void Unpaid_request_expires_or_closes_when_the_day_is_taken()
    {
        var late = NewOrder();
        Assert.True(late.AcceptAwaitingPayment(Now.AddHours(1), Now.AddHours(25)).IsSuccess);
        Assert.True(late.Expire(Now.AddHours(25)).IsSuccess);
        Assert.Equal(OrderStatus.Expired, late.Status);

        var rival = NewOrder();
        Assert.True(rival.CloseDayTaken(Now.AddHours(1)).IsSuccess);
        Assert.Equal(OrderStatus.Declined, rival.Status);
        Assert.Equal(Order.DayTakenReason, rival.CloseReason);

        // Оплаченный заказ «день занят» не закрывает.
        var paid = NewOrder();
        Assert.True(paid.Accept(Now.AddHours(1)).IsSuccess);
        Assert.Equal(OrderErrors.WrongStatus, paid.CloseDayTaken(Now.AddHours(2)).Error);
    }

    [Fact]
    public void Happy_path_accept_publish_complete()
    {
        var order = NewOrder();

        Assert.True(order.Accept(Now.AddHours(1)).IsSuccess);
        Assert.Equal(OrderErrors.TooEarlyToPublish, order.MarkPublished("https://t.me/x/1", Day.AddDays(-1), TimeSpan.FromHours(72), Now).Error);
        Assert.True(order.MarkPublished("https://t.me/x/1", Day, TimeSpan.FromHours(72), Now.AddDays(4)).IsSuccess);
        Assert.Equal(Now.AddDays(4).AddHours(72), order.AutoCompleteAt);

        // Автоматически — только после срока на проверку.
        Assert.True(order.Complete(Now.AddDays(5), automatic: true).IsFailure);
        Assert.True(order.Complete(Now.AddDays(5), automatic: false).IsSuccess);
        Assert.Equal(OrderStatus.Completed, order.Status);
        Assert.True(order.Complete(Now.AddDays(5), automatic: false).IsFailure);
    }

    [Fact]
    public void Blogger_must_answer_in_time()
    {
        var order = NewOrder();

        Assert.Equal(OrderErrors.ResponseTimeOver, order.Accept(Now.AddHours(48)).Error);
        Assert.True(order.Expire(Now.AddHours(47)).IsFailure);
        Assert.True(order.Expire(Now.AddHours(48)).IsSuccess);
        Assert.Equal(OrderStatus.Expired, order.Status);
        Assert.False(order.IsOpen);
    }

    [Fact]
    public void Company_cancels_before_answer_or_after_a_missed_day_only()
    {
        var waiting = NewOrder();
        Assert.True(waiting.Cancel(null, Day.AddDays(-4), Now).IsSuccess);

        var accepted = NewOrder();
        accepted.Accept(Now);
        Assert.Equal(OrderErrors.CancelAfterAccept, accepted.Cancel(null, Day, Now).Error);
        Assert.True(accepted.Cancel("Пост не вышел.", Day.AddDays(1), Now).IsSuccess);

        var published = NewOrder();
        published.Accept(Now);
        published.MarkPublished("https://t.me/x/1", Day, TimeSpan.FromHours(72), Now);
        Assert.Equal(OrderErrors.WrongStatus, published.Cancel(null, Day.AddDays(10), Now).Error);
    }

    [Fact]
    public void A_day_is_free_only_for_the_channel_it_was_marked_for()
    {
        var profile = BloggerProfile.Create(Guid.CreateVersion7(), Now);
        var stats = ChannelStats.Create(10_000, 3_000, 30, 20).Value;
        var telegram = profile.AddChannel(Platform.Telegram, "tashkent_food", stats, "PB-AAAAAA", Now).Value;
        var tiktok = profile.AddChannel(Platform.TikTok, "tashkent_food", stats, "PB-BBBBBB", Now).Value;
        profile.ReplaceAvailability([telegram.Id], [new DateRange(Day.AddDays(-2), Day.AddDays(2))], Day.AddDays(-4), Now);

        Assert.True(profile.IsFreeOn(telegram.Id, Day));
        Assert.False(profile.IsFreeOn(telegram.Id, Day.AddDays(3)));
        Assert.False(profile.IsFreeOn(tiktok.Id, Day));
    }

    [Theory]
    [InlineData(Platform.Telegram, "https://t.me/channel/12", true)]
    [InlineData(Platform.Telegram, "http://t.me/channel/12", false)]
    [InlineData(Platform.Telegram, "https://instagram.com/p/1", false)]
    [InlineData(Platform.YouTube, "https://youtu.be/abc", true)]
    [InlineData(Platform.Instagram, "https://www.instagram.com/reel/xyz/", true)]
    [InlineData(Platform.TikTok, "javascript:alert(1)", false)]
    public void Publication_link_must_be_on_the_platform(Platform platform, string url, bool expected) =>
        Assert.Equal(expected, PlatformRules.IsPublicationUrl(platform, url));
}
