using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.UnitTests;

/// <summary>Допы к заказу (ADR 0044) и персональная цена (ADR 0045).</summary>
public sealed class AddonDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    private static OrderAddon FromBlogger() => OrderAddon.Offer(Guid.CreateVersion7(), Guid.NewGuid(), OrderSide.Blogger, "Сторис", 100, Now);

    [Fact]
    public void Only_the_other_side_answers_and_only_once()
    {
        var addon = FromBlogger();
        Assert.Equal(OrderAddonErrors.OwnOffer, addon.Accept(OrderSide.Blogger, Now).Error);
        Assert.Equal(OrderAddonErrors.NotYours, addon.Withdraw(OrderSide.Company, Now).Error);
        Assert.True(addon.Accept(OrderSide.Company, Now).IsSuccess);
        Assert.Equal(OrderAddonErrors.AlreadyAnswered, addon.Withdraw(OrderSide.Blogger, Now).Error);
    }

    [Fact]
    public void Addon_raises_the_price_only_while_the_order_is_in_work()
    {
        var order = Order.Place(
            new OrderDraft(
                Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Kofe Lab", Guid.CreateVersion7(), Guid.CreateVersion7(), "Дилноза",
                Guid.CreateVersion7(), Platform.Telegram, "dilnoza_eats", AdFormat.Post, Money.Create(1_000_00, Currency.UZS), 400_00, null, null, 100_00,
                new DateOnly(2026, 12, 28), "Расскажите о меню."),
            Now,
            Now.AddHours(48));
        Assert.Equal(OrderAddonErrors.WrongOrderStatus, order.AddAddon(50_00, Now).Error);
        order.Accept(Now);
        Assert.True(order.AddAddon(50_00, Now).IsSuccess);
        Assert.Equal((1_050_00, 650_00, 550_00), (order.PriceMinor, order.OnlineMinor, order.BloggerPayoutMinor));
    }

    [Theory]
    [InlineData(400, 500, 100, true)]
    [InlineData(400, 400, 100, false)]
    [InlineData(400, 300, 100, false)]
    [InlineData(400, 500, 401, false)]
    public void Personal_price_applies_while_it_is_below_the_list_and_covers_the_fee(long personal, long listed, long fee, bool applies)
    {
        var channel = Guid.CreateVersion7();
        var price = PersonalPrice.Create(Guid.CreateVersion7(), channel, AdFormat.Post, Guid.CreateVersion7(), Guid.CreateVersion7(), Money.Create(personal, Currency.UZS), Now);
        Assert.Equal(applies, price.Applies(ChannelPrice.Create(channel, AdFormat.Post, Money.Create(listed, Currency.UZS), null, null, null).Value, fee));
        Assert.False(price.Applies(null, fee));
    }
}
