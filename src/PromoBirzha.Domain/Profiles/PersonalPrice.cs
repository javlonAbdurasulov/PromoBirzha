using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Profiles;

/// <summary>
/// Персональная цена (ADR 0045): блогер продаёт формат одному своему заказчику дешевле, чем в прайсе. Видят её только они двое.
/// Действует, пока она ниже прайса: блогер снизил общую цену — заказчик платит меньшую.
/// </summary>
public sealed class PersonalPrice : Entity
{
    public const int MaxPerBlogger = 200;

    private PersonalPrice()
    {
    }

    private PersonalPrice(Guid bloggerUserId, Guid channelId, AdFormat format, Guid customerUserId, Guid customerProfileId, Money price, DateTimeOffset now)
    {
        BloggerUserId = bloggerUserId;
        ChannelId = channelId;
        Format = format;
        CustomerUserId = customerUserId;
        CustomerProfileId = customerProfileId;
        AmountMinor = price.MinorUnits;
        CurrencyCode = price.Currency.Code;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid BloggerUserId { get; private set; }

    public Guid ChannelId { get; private set; }

    public AdFormat Format { get; private set; }

    public Guid CustomerUserId { get; private set; }

    /// <summary>Профиль компании или блогера-заказчика — как в заказе.</summary>
    public Guid CustomerProfileId { get; private set; }

    /// <summary>Вся сумма — через сайт, даже если в прайсе часть цены наличными.</summary>
    public long AmountMinor { get; private set; }

    public string CurrencyCode { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Money Price => Money.Create(AmountMinor, Currency.FromCode(CurrencyCode).Value);

    public static PersonalPrice Create(
        Guid bloggerUserId, Guid channelId, AdFormat format, Guid customerUserId, Guid customerProfileId, Money price, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(price.MinorUnits);
        return new PersonalPrice(bloggerUserId, channelId, format, customerUserId, customerProfileId, price, now);
    }

    public void Change(Money price, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(price.MinorUnits);
        AmountMinor = price.MinorUnits;
        CurrencyCode = price.Currency.Code;
        UpdatedAt = now;
    }

    /// <summary>Действует ли сейчас: формат в прайсе, персональная цена ниже и покрывает сбор платформы.</summary>
    public bool Applies(ChannelPrice? listed, long platformFeeMinor) =>
        listed is not null && listed.CurrencyCode == CurrencyCode && AmountMinor < listed.AmountMinor && AmountMinor >= platformFeeMinor;
}

public static class PersonalPriceErrors
{
    public static readonly Error NotFound = Error.NotFound("personal_price.not_found", "Персональная цена не найдена.");

    public static readonly Error NotCustomer = Error.Conflict(
        "personal_price.not_customer", "Персональную цену можно дать тому, кто уже завершил у вас хотя бы один заказ.");

    public static readonly Error FormatNotSold = Error.Conflict("personal_price.format_not_sold", "Этого формата нет в вашем прайсе. Сначала добавьте его туда.");

    public static readonly Error TooMany = Error.Conflict(
        "personal_price.too_many", $"Не больше {PersonalPrice.MaxPerBlogger} персональных цен. Уберите те, что больше не нужны.");
}
