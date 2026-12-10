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
    public void Reserving_a_day_splits_the_free_period()
    {
        var profile = BloggerProfile.Create(Guid.CreateVersion7(), Now);
        profile.ReplaceAvailability([new DateRange(Day.AddDays(-2), Day.AddDays(2))], Day.AddDays(-4), Now);

        Assert.True(profile.ReserveDay(Day, Now).IsSuccess);

        Assert.False(profile.IsFreeOn(Day));
        Assert.True(profile.IsFreeOn(Day.AddDays(-1)));
        Assert.True(profile.IsFreeOn(Day.AddDays(1)));
        Assert.Equal(OrderErrors.DayNotFree, profile.ReserveDay(Day, Now).Error);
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
