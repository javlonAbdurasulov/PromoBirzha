using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Profiles;

/// <summary>Персональные цены блогера для своих заказчиков (ADR 0045). В заказ цену подставляет OrderService.</summary>
internal sealed class PersonalPriceService(
    AppDbContext db, Notifier notifier, IOptions<PaymentsOptions> payments, IOptions<MarketOptions> market, TimeProvider time) : IPersonalPriceService
{
    private MarketOptions Market => market.Value;

    private long Fee => payments.Value.PlatformFeeMinor(Market.GetCurrency());

    public async Task<IReadOnlyList<PersonalPriceResponse>> ListAsync(Guid bloggerUserId, CancellationToken cancellationToken)
    {
        var prices = await db.PersonalPrices.AsNoTracking()
            .Where(p => p.BloggerUserId == bloggerUserId)
            .OrderBy(p => p.CreatedAt)
            .ToListAsync(cancellationToken);
        if (prices.Count == 0)
        {
            return [];
        }

        var channels = await db.BloggerProfiles.AsNoTracking()
            .Where(p => p.UserId == bloggerUserId)
            .SelectMany(p => p.Channels)
            .Include(c => c.Prices)
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        return prices.Select(p => ToResponse(p, channels[p.ChannelId])).ToList();
    }

    public async Task<Result<PersonalPriceResponse>> SetAsync(Guid bloggerUserId, SetPersonalPriceRequest request, CancellationToken cancellationToken)
    {
        if (!ProfileMapping.IsDefinedFormat(request.Format))
        {
            return Result.Failure<PersonalPriceResponse>(FieldErrors.Single("format", "Формат: post, story или video."));
        }

        var money = request.Price?.ToMoney();
        if (money is not { IsSuccess: true } || money.Value.Currency != Market.GetCurrency() || money.Value.MinorUnits <= Fee)
        {
            return Result.Failure<PersonalPriceResponse>(FieldErrors.Single(
                "price", $"Цена должна быть больше сбора платформы — {MoneyText.Format(Fee, Market.Currency)}."));
        }

        var format = request.Format.ToDomain();
        return await ConflictRetry.RunAsync(db, async () =>
        {
            var profile = await db.BloggerProfiles.AsNoTracking()
                .Include(p => p.Channels).ThenInclude(c => c.Prices)
                .FirstOrDefaultAsync(p => p.UserId == bloggerUserId, cancellationToken);
            var channel = profile?.FindChannel(request.ChannelId);
            if (channel is null)
            {
                return Result.Failure<PersonalPriceResponse>(ProfileErrors.ChannelNotFound);
            }

            var listed = channel.Prices.FirstOrDefault(p => p.Format == format && p.CurrencyCode == Market.Currency);
            if (listed is null)
            {
                return Result.Failure<PersonalPriceResponse>(PersonalPriceErrors.FormatNotSold);
            }

            if (money.Value.MinorUnits >= listed.AmountMinor)
            {
                return Result.Failure<PersonalPriceResponse>(FieldErrors.Single(
                    "price", $"Персональная цена должна быть ниже прайса — {MoneyText.Format(listed.AmountMinor, listed.CurrencyCode)}."));
            }

            // Только тем, с кем уже работали: иначе это рассылка скидок незнакомым компаниям.
            var customer = await db.Orders.AsNoTracking()
                .Where(o => o.BloggerUserId == bloggerUserId && o.CompanyProfileId == request.CustomerProfileId && o.Status == OrderStatus.Completed
                    && !db.Users.Any(u => u.Id == o.CompanyUserId && u.DeletedAt != null))
                .Select(o => (Guid?)o.CompanyUserId)
                .FirstOrDefaultAsync(cancellationToken);
            if (customer is not { } customerUserId)
            {
                return Result.Failure<PersonalPriceResponse>(PersonalPriceErrors.NotCustomer);
            }

            var now = time.GetUtcNow();
            var price = await db.PersonalPrices.FirstOrDefaultAsync(
                p => p.CustomerUserId == customerUserId && p.ChannelId == channel.Id && p.Format == format, cancellationToken);
            if (price is not null && price.AmountMinor == money.Value.MinorUnits)
            {
                return Result.Success(ToResponse(price, channel));
            }

            if (price is null)
            {
                if (await db.PersonalPrices.CountAsync(p => p.BloggerUserId == bloggerUserId, cancellationToken) >= PersonalPrice.MaxPerBlogger)
                {
                    return Result.Failure<PersonalPriceResponse>(PersonalPriceErrors.TooMany);
                }

                price = PersonalPrice.Create(bloggerUserId, channel.Id, format, customerUserId, request.CustomerProfileId, money.Value, now);
                db.PersonalPrices.Add(price);
            }
            else
            {
                price.Change(money.Value, now);
            }

            var amount = MoneyText.Format(price.AmountMinor, price.CurrencyCode);
            var usual = MoneyText.Format(listed.AmountMinor, listed.CurrencyCode);
            await notifier.StageAsync(
                customerUserId,
                NotificationCategory.Orders,
                $"@{channel.Handle}: персональная цена для вас",
                $"{amount} вместо {usual}. Она уже действует: откройте цены в профиле блогера.",
                $"bloggers/{profile!.Id}",
                $"""
                Здравствуйте!

                @{channel.Handle} назначил вам персональную цену: {amount} вместо {usual}.
                Она подставится сама, когда вы будете заказывать: {notifier.Link($"bloggers/{profile.Id}?tab=prices")}
                """,
                price.Id,
                cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(ToResponse(price, channel));
        });
    }

    public async Task<Result> RemoveAsync(Guid bloggerUserId, Guid priceId, CancellationToken cancellationToken)
    {
        var removed = await db.PersonalPrices.Where(p => p.Id == priceId && p.BloggerUserId == bloggerUserId).ExecuteDeleteAsync(cancellationToken);
        return removed == 0 ? Result.Failure(PersonalPriceErrors.NotFound) : Result.Success();
    }

    public async Task<IReadOnlyList<MyPriceResponse>> MineAsync(Guid customerUserId, Guid bloggerProfileId, CancellationToken cancellationToken)
    {
        var channels = await db.BloggerProfiles.AsNoTracking()
            .Where(p => p.Id == bloggerProfileId)
            .SelectMany(p => p.Channels)
            .Include(c => c.Prices)
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var ids = channels.Keys.ToList();
        var prices = await db.PersonalPrices.AsNoTracking()
            .Where(p => p.CustomerUserId == customerUserId && ids.Contains(p.ChannelId))
            .ToListAsync(cancellationToken);
        return prices
            .Where(p => p.Applies(Listed(p, channels[p.ChannelId]), Fee))
            .Select(p => new MyPriceResponse(p.ChannelId, p.Format.ToCode(), MoneyDto.From(p.Price)))
            .ToList();
    }

    private static ChannelPrice? Listed(PersonalPrice price, BloggerChannel channel) =>
        channel.Prices.FirstOrDefault(p => p.Format == price.Format && p.CurrencyCode == price.CurrencyCode);

    private PersonalPriceResponse ToResponse(PersonalPrice price, BloggerChannel channel)
    {
        var listed = Listed(price, channel);
        return new PersonalPriceResponse(
            price.Id,
            price.CustomerProfileId,
            price.ChannelId,
            channel.Platform.ToCode(),
            channel.Handle,
            price.Format.ToCode(),
            MoneyDto.From(price.Price),
            listed is null ? null : MoneyDto.From(listed.Price),
            price.Applies(listed, Fee));
    }
}
