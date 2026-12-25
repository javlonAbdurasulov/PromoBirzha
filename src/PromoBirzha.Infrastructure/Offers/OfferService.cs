using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Offers;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Offers;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Orders;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.Infrastructure.Reviews;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Offers;

/// <summary>Предложения компаний блогерам: амбассадорство, интеграция в видео, баннер (ADR 0039). Денег не касается.</summary>
internal sealed class OfferService(
    AppDbContext db,
    Notifier notifier,
    IOptions<OrdersOptions> orders,
    IOptions<MarketOptions> market,
    TimeProvider time) : IOfferService
{
    private const int ListShown = 100;
    private const int MessagesShown = 200;
    private const int PreviewLength = 140;

    private MarketOptions Market => market.Value;

    public async Task<Result<OfferResponse>> CreateAsync(Guid companyUserId, CreateOfferRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (request.RequestId == Guid.Empty)
        {
            errors.Add("requestId", "Нужен случайный UUID запроса.");
        }

        if (!Enum.IsDefined(request.Kind))
        {
            errors.Add("kind", "Выберите, что предлагаете.");
        }

        var title = ProfileValidation.Text(errors, "title", request.Title, Offer.TitleMaxLength, required: true, Offer.TitleMinLength);
        var text = ProfileValidation.Text(errors, "text", request.Text, Offer.TextMaxLength, required: true, Offer.TextMinLength);
        Money? budget = null;
        if (request.Budget is { } dto)
        {
            var money = dto.ToMoney();
            if (money.IsFailure || money.Value.Currency != Market.GetCurrency() || money.Value.MinorUnits <= 0)
            {
                errors.Add("budget", $"Укажите сумму больше нуля в {Market.Currency} или оставьте пустым.");
            }
            else
            {
                budget = money.Value;
            }
        }

        if (errors.HasErrors)
        {
            return Result.Failure<OfferResponse>(errors.ToError());
        }

        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var existing = await db.Offers.AsNoTracking()
                .FirstOrDefaultAsync(o => o.CompanyUserId == companyUserId && o.RequestId == request.RequestId, cancellationToken);
            if (existing is not null)
            {
                return Result.Success(existing);
            }

            var company = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == companyUserId, cancellationToken);
            if (company is null)
            {
                return Result.Failure<Offer>(OrderErrors.CompanyProfileRequired);
            }

            // Блогер, которому интересно, сразу увидит, куда звонить.
            if (string.IsNullOrEmpty(company.Phone))
            {
                return Result.Failure<Offer>(OrderErrors.CompanyPhoneRequired);
            }

            var bloggerUserId = await db.BloggerProfiles.AsNoTracking()
                .Where(p => p.Id == request.BloggerProfileId && !db.Users.Any(u => u.Id == p.UserId && u.DeletedAt != null))
                .Select(p => (Guid?)p.UserId)
                .FirstOrDefaultAsync(cancellationToken);
            if (bloggerUserId is not { } recipient)
            {
                return Result.Failure<Offer>(ProfileErrors.ProfileNotFound);
            }

            var now = time.GetUtcNow();
            var recently = now.AddDays(-Offer.RepeatDays);
            if (await db.Offers.AnyAsync(o => o.CompanyUserId == companyUserId && o.BloggerUserId == recipient && o.CreatedAt > recently, cancellationToken))
            {
                return Result.Failure<Offer>(OfferErrors.TooSoon);
            }

            var limit = orders.Value.OffersPerDay;
            var today = OrderService.StartOfDay(ProfileValidation.Today(Market.DefaultTimeZone, now), Market.DefaultTimeZone);
            if (await db.Offers.CountAsync(o => o.CompanyUserId == companyUserId && o.CreatedAt >= today, cancellationToken) >= limit)
            {
                return Result.Failure<Offer>(OfferErrors.DailyLimit(limit));
            }

            var offer = Offer.Create(
                new OfferDraft(
                    request.RequestId, companyUserId, company.Id, recipient, request.BloggerProfileId, (OfferKind)(int)request.Kind, title!, text!, budget),
                now);
            db.Offers.Add(offer);
            await StageAsync(
                offer.BloggerUserId,
                offer,
                $"{company.Name} предлагает {KindText(offer.Kind)}",
                $"{offer.Title}. {(offer.Budget is null ? "Цену назовёте вы. " : string.Empty)}Ответить можно до {Day(offer.RespondBy)}.",
                $"{company.Name} предлагает вам {KindText(offer.Kind)}: «{offer.Title}».",
                cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(offer);
        });

        return await RespondAsync(result, companyUserId, cancellationToken);
    }

    public async Task<IReadOnlyList<OfferResponse>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var list = await Visible(userId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(ListShown)
            .ToListAsync(cancellationToken);
        return await ToResponsesAsync(list, userId, cancellationToken);
    }

    public async Task<Result<OfferResponse>> GetAsync(Guid userId, Guid offerId, CancellationToken cancellationToken)
    {
        var offer = await Visible(userId).FirstOrDefaultAsync(o => o.Id == offerId, cancellationToken);
        return await RespondAsync(offer is null ? Result.Failure<Offer>(OfferErrors.NotFound) : Result.Success(offer), userId, cancellationToken);
    }

    public Task<Result<OfferResponse>> InterestedAsync(Guid bloggerUserId, Guid offerId, CancellationToken cancellationToken) =>
        ChangeAsync(
            bloggerUserId,
            offerId,
            o => o.BloggerUserId == bloggerUserId,
            (offer, now) => offer.MarkInterested(now),
            async offer =>
            {
                var blogger = await BloggerNameAsync(offer.BloggerProfileId, cancellationToken);
                await StageAsync(
                    offer.CompanyUserId,
                    offer,
                    $"{blogger}: интересно",
                    $"Предложение «{offer.Title}». Можно переписываться и созвониться.",
                    $"{blogger} заинтересовался вашим предложением «{offer.Title}». Теперь вы можете переписываться на сайте.",
                    cancellationToken);
            },
            cancellationToken);

    public Task<Result<OfferResponse>> DeclineAsync(Guid bloggerUserId, Guid offerId, DeclineOfferRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var reason = ProfileValidation.Text(errors, "reason", request.Reason, Offer.ReasonMaxLength, required: false);
        if (errors.HasErrors)
        {
            return Task.FromResult(Result.Failure<OfferResponse>(errors.ToError()));
        }

        return ChangeAsync(
            bloggerUserId,
            offerId,
            o => o.BloggerUserId == bloggerUserId,
            (offer, now) => offer.Decline(reason, now),
            async offer =>
            {
                var blogger = await BloggerNameAsync(offer.BloggerProfileId, cancellationToken);
                await StageAsync(
                    offer.CompanyUserId,
                    offer,
                    $"{blogger}: предложение не подошло",
                    reason is null ? $"«{offer.Title}»." : $"«{offer.Title}». Причина: {reason}",
                    $"{blogger} отклонил предложение «{offer.Title}»." + (reason is null ? string.Empty : $" Причина: {reason}"),
                    cancellationToken);
            },
            cancellationToken);
    }

    public Task<Result<OfferResponse>> WithdrawAsync(Guid companyUserId, Guid offerId, CancellationToken cancellationToken) =>
        ChangeAsync(companyUserId, offerId, o => o.CompanyUserId == companyUserId, (offer, now) => offer.Withdraw(now), _ => Task.CompletedTask, cancellationToken);

    public Task<Result<OfferResponse>> CloseAsync(Guid userId, Guid offerId, CancellationToken cancellationToken) =>
        ChangeAsync(
            userId,
            offerId,
            o => o.IsParty(userId),
            (offer, now) => offer.Close(now),
            offer => StageAsync(
                offer.CompanyUserId == userId ? offer.BloggerUserId : offer.CompanyUserId,
                offer,
                "Разговор завершён",
                $"Предложение «{offer.Title}»: другая сторона завершила разговор.",
                $"По предложению «{offer.Title}» другая сторона завершила разговор. Переписка остаётся на сайте.",
                cancellationToken),
            cancellationToken);

    public async Task<Result<IReadOnlyList<OfferMessageResponse>>> MessagesAsync(Guid userId, Guid offerId, CancellationToken cancellationToken)
    {
        var offer = await Visible(userId).FirstOrDefaultAsync(o => o.Id == offerId, cancellationToken);
        if (offer is null)
        {
            return Result.Failure<IReadOnlyList<OfferMessageResponse>>(OfferErrors.NotFound);
        }

        var list = await db.OfferMessages.AsNoTracking()
            .Where(m => m.OfferId == offerId)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
            .Take(MessagesShown)
            .ToListAsync(cancellationToken);
        list.Reverse();
        return Result.Success<IReadOnlyList<OfferMessageResponse>>(list.Select(m => ToResponse(m, offer)).ToList());
    }

    public async Task<Result<OfferMessageResponse>> SendAsync(Guid userId, Guid offerId, SendOfferMessageRequest request, CancellationToken cancellationToken)
    {
        var text = request.Text?.Trim() ?? string.Empty;
        if (text.Length is 0 or > OfferMessage.MaxLength)
        {
            return Result.Failure<OfferMessageResponse>(FieldErrors.Single("text", $"Напишите сообщение, до {OfferMessage.MaxLength} символов."));
        }

        if (request.ClientId == Guid.Empty)
        {
            return Result.Failure<OfferMessageResponse>(FieldErrors.Single("clientId", "Нужен случайный UUID сообщения."));
        }

        return await ConflictRetry.RunAsync(db, async () =>
        {
            var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == offerId && (o.CompanyUserId == userId || o.BloggerUserId == userId), cancellationToken);
            if (offer is null || Hidden(offer, userId))
            {
                return Result.Failure<OfferMessageResponse>(OfferErrors.NotFound);
            }

            var existing = await db.OfferMessages.AsNoTracking()
                .FirstOrDefaultAsync(m => m.OfferId == offerId && m.AuthorUserId == userId && m.ClientId == request.ClientId, cancellationToken);
            if (existing is not null)
            {
                return Result.Success(ToResponse(existing, offer));
            }

            if (offer.Status != OfferStatus.Interested)
            {
                return Result.Failure<OfferMessageResponse>(OfferErrors.ChatClosed);
            }

            var now = time.GetUtcNow();
            var toCompany = offer.BloggerUserId == userId;
            var recipient = toCompany ? offer.CompanyUserId : offer.BloggerUserId;
            var readAt = toCompany ? offer.CompanyReadAt : offer.BloggerReadAt;

            // Один разговор — одно уведомление, пока человек не откроет переписку (как в заказах).
            var hasUnread = await db.OfferMessages.AnyAsync(
                m => m.OfferId == offerId && m.AuthorUserId == userId && (readAt == null || m.CreatedAt > readAt), cancellationToken);
            var message = new OfferMessage(offerId, userId, text, request.ClientId, now);
            db.OfferMessages.Add(message);
            offer.MarkRead(userId, now);
            if (!hasUnread)
            {
                var from = toCompany
                    ? await BloggerNameAsync(offer.BloggerProfileId, cancellationToken)
                    : await db.CompanyProfiles.Where(c => c.Id == offer.CompanyProfileId).Select(c => c.Name).FirstAsync(cancellationToken);
                await StageAsync(
                    recipient,
                    offer,
                    $"Сообщение от {from}",
                    text.Length > PreviewLength ? text[..PreviewLength].TrimEnd() + "…" : text,
                    $"{from} пишет вам о предложении «{offer.Title}».",
                    cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(ToResponse(message, offer));
        });
    }

    public Task<Result> MarkReadAsync(Guid userId, Guid offerId, CancellationToken cancellationToken) =>
        ConflictRetry.RunUnitAsync(db, async () =>
        {
            var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == offerId && (o.CompanyUserId == userId || o.BloggerUserId == userId), cancellationToken);
            if (offer is null || Hidden(offer, userId))
            {
                return Result.Failure(OfferErrors.NotFound);
            }

            offer.MarkRead(userId, time.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        });

    /// <summary>Забранное предложение блогеру не показываем: отвечать уже не на что.</summary>
    private IQueryable<Offer> Visible(Guid userId) => db.Offers.AsNoTracking()
        .Where(o => o.CompanyUserId == userId || (o.BloggerUserId == userId && o.Status != OfferStatus.Withdrawn));

    private static bool Hidden(Offer offer, Guid userId) => offer.BloggerUserId == userId && offer.Status == OfferStatus.Withdrawn;

    private async Task<Result<OfferResponse>> ChangeAsync(
        Guid userId,
        Guid offerId,
        Func<Offer, bool> allowed,
        Func<Offer, DateTimeOffset, Result> change,
        Func<Offer, Task> notify,
        CancellationToken cancellationToken)
    {
        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == offerId, cancellationToken);
            if (offer is null || !allowed(offer) || Hidden(offer, userId))
            {
                return Result.Failure<Offer>(OfferErrors.NotFound);
            }

            var now = time.GetUtcNow();
            var changed = change(offer, now);
            if (changed.IsFailure)
            {
                return Result.Failure<Offer>(changed.Error);
            }

            offer.MarkRead(userId, now);
            await notify(offer);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(offer);
        });
        return await RespondAsync(result, userId, cancellationToken);
    }

    private async Task<Result<OfferResponse>> RespondAsync(Result<Offer> result, Guid viewerId, CancellationToken cancellationToken) => result.IsFailure
        ? Result.Failure<OfferResponse>(result.Error)
        : Result.Success((await ToResponsesAsync([result.Value], viewerId, cancellationToken))[0]);

    private async Task<IReadOnlyList<OfferResponse>> ToResponsesAsync(List<Offer> list, Guid viewerId, CancellationToken cancellationToken)
    {
        if (list.Count == 0)
        {
            return [];
        }

        var companyIds = list.Select(o => o.CompanyProfileId).Distinct().ToList();
        var companies = await db.CompanyProfiles.AsNoTracking().Where(c => companyIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var trust = await TrustQueries.ForManyAsync(db, companyIds, OrderSide.Blogger, cancellationToken);
        var bloggerIds = list.Select(o => o.BloggerProfileId).Distinct().ToList();
        var bloggers = await db.BloggerProfiles.AsNoTracking()
            .Include(p => p.Channels)
            .Where(p => bloggerIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var ids = list.Select(o => o.Id).ToList();
        var unread = await (
                from m in db.OfferMessages.AsNoTracking()
                where ids.Contains(m.OfferId) && m.AuthorUserId != viewerId
                join o in db.Offers.AsNoTracking() on m.OfferId equals o.Id
                let readAt = o.CompanyUserId == viewerId ? o.CompanyReadAt : o.BloggerReadAt
                where readAt == null || m.CreatedAt > readAt
                group m by m.OfferId into g
                select new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        var pitches = await db.Pitches.AsNoTracking()
            .Where(p => p.OfferId != null && ids.Contains(p.OfferId.Value))
            .GroupBy(p => p.OfferId!.Value)
            .Select(g => new { g.Key, Id = g.OrderByDescending(p => p.CreatedAt).Select(p => p.Id).First() })
            .ToDictionaryAsync(x => x.Key, x => x.Id, cancellationToken);

        var now = time.GetUtcNow();
        return list.Select(o =>
        {
            var side = o.CompanyUserId == viewerId ? OfferSide.Company : OfferSide.Blogger;
            var open = o.Status == OfferStatus.Interested;
            var company = companies[o.CompanyProfileId];
            var blogger = bloggers[o.BloggerProfileId];
            return new OfferResponse(
                o.Id,
                side,
                o.Status == OfferStatus.Sent && !o.AwaitsAnswer(now) ? OfferState.Expired : (OfferState)(int)o.Status,
                (OfferKindCode)(int)o.Kind,
                o.Title,
                o.Text,
                o.Budget is { } budget ? MoneyDto.From(budget) : null,
                o.CreatedAt.UtcDateTime,
                o.RespondBy.UtcDateTime,
                o.AnsweredAt?.UtcDateTime,
                o.DeclineReason,
                new OfferCompanyResponse(
                    company.Id, company.Name, company.Industry, company.City, ProfileMapping.MediaUrl(company.LogoFileId),
                    open && side == OfferSide.Blogger ? company.Phone : null, trust[company.Id]),
                new OfferBloggerResponse(
                    blogger.Id, blogger.DisplayName, blogger.MainChannel?.Handle, blogger.Niche, ProfileMapping.MediaUrl(blogger.AvatarFileId),
                    open && side == OfferSide.Company ? blogger.Phone : null),
                unread.GetValueOrDefault(o.Id),
                side == OfferSide.Blogger && o.BloggerReadAt == null && o.AwaitsAnswer(now),
                pitches.TryGetValue(o.Id, out var pitchId) ? pitchId : null);
        }).ToList();
    }

    private static OfferMessageResponse ToResponse(OfferMessage message, Offer offer) => new(
        message.Id, message.AuthorUserId == offer.CompanyUserId ? OfferSide.Company : OfferSide.Blogger, message.Text, message.CreatedAt.UtcDateTime);

    private async Task<string> BloggerNameAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var profile = await db.BloggerProfiles.AsNoTracking().Include(p => p.Channels).FirstAsync(p => p.Id == profileId, cancellationToken);
        return profile.MainChannel is { } main ? $"@{main.Handle}" : profile.DisplayName;
    }

    private Task StageAsync(Guid userId, Offer offer, string title, string text, string emailText, CancellationToken cancellationToken) => notifier.StageAsync(
        userId,
        NotificationCategory.Orders,
        title,
        text,
        $"offers/{offer.Id}",
        $"""
        Здравствуйте!

        {emailText}
        Открыть: {notifier.Link($"offers/{offer.Id}")}
        """,
        null,
        cancellationToken);

    private string Day(DateTimeOffset moment) => OrderService.Day(ProfileValidation.Today(Market.DefaultTimeZone, moment));

    private static string KindText(OfferKind kind) => kind switch
    {
        OfferKind.Ambassador => "амбассадорство",
        OfferKind.VideoIntegration => "интеграцию в видео",
        OfferKind.Post => "обычную рекламу",
        _ => "баннер",
    };
}
