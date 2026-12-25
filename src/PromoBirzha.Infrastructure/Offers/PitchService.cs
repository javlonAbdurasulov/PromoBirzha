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

/// <summary>Предложения блогеров компаниям: своя цена и день, торг по очереди (ADR 0040). Деньги — в OrderService.Pitches.</summary>
internal sealed class PitchService(
    AppDbContext db,
    Notifier notifier,
    IOptions<OrdersOptions> orders,
    IOptions<PaymentsOptions> payments,
    IOptions<MarketOptions> market,
    TimeProvider time) : IPitchService
{
    private const int ListShown = 100;

    private MarketOptions Market => market.Value;

    private DateOnly Today => ProfileValidation.Today(Market.DefaultTimeZone, time.GetUtcNow());

    public async Task<Result<PitchResponse>> CreateAsync(Guid bloggerUserId, CreatePitchRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (request.RequestId == Guid.Empty)
        {
            errors.Add("requestId", "Нужен случайный UUID запроса.");
        }

        // В ответ на предложение компании задача уже описана ею: блогер называет только цену.
        var answering = request.OfferId is not null;
        var title = answering ? null : ProfileValidation.Text(errors, "title", request.Title, Pitch.TitleMaxLength, required: true, Pitch.TitleMinLength);
        var text = answering ? null : ProfileValidation.Text(errors, "text", request.Text, Pitch.TextMaxLength, required: true, Pitch.TextMinLength);
        var message = ProfileValidation.Text(errors, "message", request.Message, Pitch.MessageMaxLength, required: false);
        if (request.KeepDays is < 1 or > Pitch.MaxKeepDays)
        {
            errors.Add("keepDays", $"От 1 до {Pitch.MaxKeepDays} дней или оставьте пустым.");
        }

        var price = Terms(errors, request.Price, request.PublishOn);
        if (errors.HasErrors)
        {
            return Result.Failure<PitchResponse>(errors.ToError());
        }

        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var existing = await db.Pitches.AsNoTracking()
                .FirstOrDefaultAsync(p => p.BloggerUserId == bloggerUserId && p.RequestId == request.RequestId, cancellationToken);
            if (existing is not null)
            {
                return Result.Success(existing);
            }

            var companyUserId = await db.CompanyProfiles.AsNoTracking()
                .Where(c => c.Id == request.CompanyProfileId && !db.Users.Any(u => u.Id == c.UserId && u.DeletedAt != null))
                .Select(c => (Guid?)c.UserId)
                .FirstOrDefaultAsync(cancellationToken);
            if (companyUserId is not { } recipient)
            {
                return Result.Failure<Pitch>(PitchErrors.CompanyNotFound);
            }

            var profile = await db.BloggerProfiles.WithDays().FirstOrDefaultAsync(p => p.UserId == bloggerUserId, cancellationToken);
            var channel = profile?.FindChannel(request.ChannelId);
            if (profile is null || channel is null)
            {
                return Result.Failure<Pitch>(FieldErrors.Single("channelId", "Выберите свою площадку."));
            }

            if (!channel.IsOwnershipVerified)
            {
                return Result.Failure<Pitch>(PitchErrors.ChannelNotVerified);
            }

            if (!Market.AdsAllowed(channel.Platform))
            {
                return Result.Failure<Pitch>(FieldErrors.Single("channelId", "На этой площадке реклама сейчас запрещена."));
            }

            if (!ProfileMapping.IsDefinedFormat(request.Format) || !PlatformRules.Supports(channel.Platform, request.Format.ToDomain()))
            {
                return Result.Failure<Pitch>(FieldErrors.Single("format", "На этой площадке нет такого формата."));
            }

            if (request.PublishOn is { } day)
            {
                if (!profile.IsFreeOn(channel.Id, day))
                {
                    return Result.Failure<Pitch>(FieldErrors.Single("publishOn", "Этот день не отмечен свободным. Отметьте его в «Свободных датах»."));
                }

                if (await db.IsFullAsync(profile, channel.Id, request.Format.ToDomain(), day, cancellationToken))
                {
                    return Result.Failure<Pitch>(FieldErrors.Single("publishOn", "Этот день уже занят другим заказом. Выберите другой."));
                }
            }

            var now = time.GetUtcNow();
            Offer? offer = null;
            if (request.OfferId is { } offerId)
            {
                offer = await db.Offers.FirstOrDefaultAsync(
                    o => o.Id == offerId && o.BloggerUserId == bloggerUserId && o.CompanyUserId == recipient, cancellationToken);
                if (offer is null || !(offer.AwaitsAnswer(now) || offer.Status == OfferStatus.Interested))
                {
                    return Result.Failure<Pitch>(PitchErrors.OfferGone);
                }

                title = offer.Title;
                text = offer.Text;
            }

            var allowed = await MayWriteAsync(bloggerUserId, recipient, offer is not null, now, cancellationToken);
            if (allowed.IsFailure)
            {
                return Result.Failure<Pitch>(allowed.Error);
            }

            // Назвал цену — значит, интересно: открываем и переписку с телефонами (ADR 0039).
            if (offer is { Status: OfferStatus.Sent })
            {
                offer.MarkInterested(now);
                offer.MarkRead(bloggerUserId, now);
            }

            var pitch = Pitch.Create(
                new PitchDraft(
                    request.RequestId, bloggerUserId, profile.Id, recipient, request.CompanyProfileId, channel.Id, channel.Platform, channel.Handle,
                    request.Format.ToDomain(), title!, text!, request.KeepDays, price!.Value, request.PublishOn, message, offer?.Id),
                now,
                RespondBy(now, request.PublishOn));
            db.Pitches.Add(pitch);
            await StageAsync(
                pitch.CompanyUserId,
                pitch,
                offer is null ? $"@{pitch.Handle} предлагает рекламу" : $"@{pitch.Handle} называет цену",
                $"«{pitch.Title}»: {TermsText(pitch)}. Можно согласиться или назвать свою цену.",
                (offer is null ? $"@{pitch.Handle} предлагает вам рекламу" : $"@{pitch.Handle} называет цену на ваше предложение")
                + $" «{pitch.Title}»: {TermsText(pitch)}. Можно согласиться, назвать свои условия или отказаться.",
                cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(pitch);
        });
        return await RespondAsync(result, bloggerUserId, cancellationToken);
    }

    public async Task<IReadOnlyList<PitchResponse>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var list = await db.Pitches.AsNoTracking()
            .Where(p => p.CompanyUserId == userId || p.BloggerUserId == userId)
            .OrderByDescending(p => p.CreatedAt)
            .Take(ListShown)
            .ToListAsync(cancellationToken);
        return await ToResponsesAsync(list, userId, cancellationToken);
    }

    public async Task<Result<PitchResponse>> GetAsync(Guid userId, Guid pitchId, CancellationToken cancellationToken)
    {
        var pitch = await db.Pitches.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == pitchId && (p.CompanyUserId == userId || p.BloggerUserId == userId), cancellationToken);
        return await RespondAsync(pitch is null ? Result.Failure<Pitch>(PitchErrors.NotFound) : Result.Success(pitch), userId, cancellationToken);
    }

    public async Task<Result<PitchResponse>> CounterAsync(Guid userId, Guid pitchId, CounterPitchRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var message = ProfileValidation.Text(errors, "message", request.Message, Pitch.MessageMaxLength, required: false);
        var price = Terms(errors, request.Price, request.PublishOn);
        if (errors.HasErrors)
        {
            return Result.Failure<PitchResponse>(errors.ToError());
        }

        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var pitch = await db.Pitches.FirstOrDefaultAsync(p => p.Id == pitchId, cancellationToken);
            if (pitch?.SideOf(userId) is not { } side)
            {
                return Result.Failure<Pitch>(PitchErrors.NotFound);
            }

            var now = time.GetUtcNow();
            var can = pitch.CanAnswer(side, request.Round, now);
            if (can.IsFailure)
            {
                return Result.Failure<Pitch>(can.Error);
            }

            // Назвал цену — согласился на неё: заказ появится без второго вопроса, и телефон в нём нужен сразу.
            if (side == OrderSide.Company
                && !await db.CompanyProfiles.AnyAsync(c => c.UserId == userId && c.Phone != null && c.Phone != string.Empty, cancellationToken))
            {
                return Result.Failure<Pitch>(OrderErrors.CompanyPhoneRequired);
            }

            var profile = await db.BloggerProfiles.WithDays().FirstAsync(p => p.Id == pitch.BloggerProfileId, cancellationToken);
            if (profile.FindChannel(pitch.ChannelId) is null)
            {
                return Result.Failure<Pitch>(PitchErrors.ChannelGone);
            }

            if (request.PublishOn is { } day
                && (!profile.IsFreeOn(pitch.ChannelId, day) || await db.IsFullAsync(profile, pitch.ChannelId, pitch.Format, day, cancellationToken)))
            {
                return Result.Failure<Pitch>(FieldErrors.Single("publishOn", "Этот день у блогера не свободен. Выберите другой."));
            }

            var countered = pitch.Counter(side, request.Round, price!.Value.MinorUnits, request.PublishOn, message, now, RespondBy(now, request.PublishOn));
            if (countered.IsFailure)
            {
                return Result.Failure<Pitch>(countered.Error);
            }

            var (recipient, from) = await OtherSideAsync(pitch, side, cancellationToken);
            await StageAsync(
                recipient,
                pitch,
                $"{from}: другие условия",
                $"«{pitch.Title}»: {TermsText(pitch)}. Согласитесь или назовите свои.",
                $"{from} предлагает другие условия по «{pitch.Title}»: {TermsText(pitch)}.",
                cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(pitch);
        });
        return await RespondAsync(result, userId, cancellationToken);
    }

    public async Task<Result<PitchResponse>> DeclineAsync(Guid userId, Guid pitchId, DeclinePitchRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var reason = ProfileValidation.Text(errors, "reason", request.Reason, Pitch.MessageMaxLength, required: false);
        if (errors.HasErrors)
        {
            return Result.Failure<PitchResponse>(errors.ToError());
        }

        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var pitch = await db.Pitches.FirstOrDefaultAsync(p => p.Id == pitchId, cancellationToken);
            if (pitch?.SideOf(userId) is not { } side)
            {
                return Result.Failure<Pitch>(PitchErrors.NotFound);
            }

            var declined = pitch.Decline(side, reason, time.GetUtcNow());
            if (declined.IsFailure)
            {
                return Result.Failure<Pitch>(declined.Error);
            }

            var (recipient, from) = await OtherSideAsync(pitch, side, cancellationToken);
            await StageAsync(
                recipient,
                pitch,
                $"{from}: не договорились",
                reason is null ? $"Предложение «{pitch.Title}» закрыто." : $"Предложение «{pitch.Title}» закрыто. Причина: {reason}",
                $"{from} закрыл предложение «{pitch.Title}»." + (reason is null ? string.Empty : $" Причина: {reason}"),
                cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(pitch);
        });
        return await RespondAsync(result, userId, cancellationToken);
    }

    /// <summary>
    /// Одно открытое предложение компании; после отказа или молчания — раз в 30 дней; 10 новых в день.
    /// Если компания сама позвала блогера и разговор открыт (ADR 0039), 30 дней ждать не нужно: цену ждут.
    /// </summary>
    private async Task<Result> MayWriteAsync(Guid bloggerUserId, Guid companyUserId, bool answering, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var previous = db.Pitches.Where(p => p.BloggerUserId == bloggerUserId && p.CompanyUserId == companyUserId);
        if (await previous.AnyAsync(p => p.Status == PitchStatus.Open && p.RespondBy > now, cancellationToken))
        {
            return Result.Failure(PitchErrors.AlreadyOpen);
        }

        var recently = now.AddDays(-Pitch.RepeatDays);
        if (!answering
            && await previous.AnyAsync(p => p.Status != PitchStatus.Accepted && p.CreatedAt > recently, cancellationToken)
            && !await db.Offers.AnyAsync(
                o => o.CompanyUserId == companyUserId && o.BloggerUserId == bloggerUserId && o.Status == OfferStatus.Interested, cancellationToken))
        {
            return Result.Failure(PitchErrors.TooSoon);
        }

        var limit = orders.Value.OffersPerDay;
        var start = OrderService.StartOfDay(Today, Market.DefaultTimeZone);
        return await db.Pitches.CountAsync(p => p.BloggerUserId == bloggerUserId && p.CreatedAt >= start, cancellationToken) >= limit
            ? Result.Failure(PitchErrors.DailyLimit(limit))
            : Result.Success();
    }

    private Money? Terms(FieldErrors errors, MoneyDto? dto, DateOnly? publishOn)
    {
        var today = Today;
        if (publishOn is { } day && (day < today || day > today.AddDays(Pitch.HorizonDays)))
        {
            errors.Add("publishOn", $"Не раньше сегодняшнего дня и не дальше чем через {Pitch.HorizonDays} дней.");
        }

        var money = dto?.ToMoney();
        if (money is not { IsSuccess: true } || money.Value.Currency != Market.GetCurrency() || money.Value.MinorUnits <= 0)
        {
            errors.Add("price", $"Укажите сумму больше нуля в {Market.Currency}.");
            return null;
        }

        var fee = payments.Value.PlatformFeeMinor(Market.GetCurrency());
        if (money.Value.MinorUnits <= fee)
        {
            errors.Add("price", $"Цена должна быть больше сбора платформы — {MoneyText.Format(fee, Market.Currency)}.");
        }

        return money.Value;
    }

    /// <summary>7 дней, но не дольше дня выхода включительно, если он выбран.</summary>
    private DateTimeOffset RespondBy(DateTimeOffset now, DateOnly? publishOn)
    {
        var week = now.AddDays(Pitch.RespondDays);
        if (publishOn is not { } day)
        {
            return week;
        }

        var dayOver = OrderService.StartOfDay(day.AddDays(1), Market.DefaultTimeZone);
        return week < dayOver ? week : dayOver;
    }

    private async Task<(Guid UserId, string From)> OtherSideAsync(Pitch pitch, OrderSide side, CancellationToken cancellationToken) => side == OrderSide.Blogger
        ? (pitch.CompanyUserId, $"@{pitch.Handle}")
        : (pitch.BloggerUserId, await db.CompanyProfiles.Where(c => c.Id == pitch.CompanyProfileId).Select(c => c.Name).FirstAsync(cancellationToken));

    private static string TermsText(Pitch pitch) => $"{MoneyText.Format(pitch.PriceMinor, pitch.Currency)}, "
        + (pitch.PublishOn is { } day ? $"выход {OrderService.Day(day)}" : "день выхода ещё не выбран");

    private Task StageAsync(Guid userId, Pitch pitch, string title, string text, string emailText, CancellationToken cancellationToken) => notifier.StageAsync(
        userId,
        NotificationCategory.Orders,
        title,
        text,
        $"pitches/{pitch.Id}",
        $"""
        Здравствуйте!

        {emailText}
        Открыть: {notifier.Link($"pitches/{pitch.Id}")}
        """,
        null,
        cancellationToken);

    private async Task<Result<PitchResponse>> RespondAsync(Result<Pitch> result, Guid viewerId, CancellationToken cancellationToken) => result.IsFailure
        ? Result.Failure<PitchResponse>(result.Error)
        : Result.Success((await ToResponsesAsync([result.Value], viewerId, cancellationToken))[0]);

    private async Task<IReadOnlyList<PitchResponse>> ToResponsesAsync(List<Pitch> list, Guid viewerId, CancellationToken cancellationToken)
    {
        if (list.Count == 0)
        {
            return [];
        }

        var companyIds = list.Select(p => p.CompanyProfileId).Distinct().ToList();
        var companies = await db.CompanyProfiles.AsNoTracking().Where(c => companyIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var trust = await TrustQueries.ForManyAsync(db, companyIds, OrderSide.Blogger, cancellationToken);
        var bloggerIds = list.Select(p => p.BloggerProfileId).Distinct().ToList();
        var bloggers = await db.BloggerProfiles.AsNoTracking().Where(p => bloggerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
        var now = time.GetUtcNow();
        var stuck = await StuckAsync(list, now, cancellationToken);

        return list.Select(p =>
        {
            var side = p.CompanyUserId == viewerId ? OrderSide.Company : OrderSide.Blogger;
            var open = p.IsOpen(now);
            var company = companies[p.CompanyProfileId];
            var blogger = bloggers[p.BloggerProfileId];
            var currency = Currency.FromCode(p.Currency).Value;
            return new PitchResponse(
                p.Id,
                Code(side),
                p.Status == PitchStatus.Open && !open ? PitchState.Expired : (PitchState)(int)p.Status,
                open && p.NamedBy != side,
                p.Round,
                p.Title,
                p.Text,
                p.ChannelId,
                p.Platform.ToCode(),
                p.Handle,
                p.Format.ToCode(),
                MoneyDto.From(p.Price),
                p.PublishOn,
                stuck.Contains(p.Id),
                p.KeepDays,
                p.CreatedAt.UtcDateTime,
                p.RespondBy.UtcDateTime,
                p.ClosedBy is { } by ? Code(by) : null,
                p.DeclineReason,
                p.OrderId,
                p.OfferId,
                new OfferCompanyResponse(company.Id, company.Name, company.Industry, company.City, ProfileMapping.MediaUrl(company.LogoFileId), null, trust[company.Id]),
                new OfferBloggerResponse(blogger.Id, blogger.DisplayName, p.Handle, blogger.Niche, ProfileMapping.MediaUrl(blogger.AvatarFileId), null),
                p.History.OrderBy(h => h.Round)
                    .Select(h => new PitchTermsResponse(
                        h.Round, Code(h.Side), MoneyDto.From(Money.Create(h.PriceMinor, currency)), h.PublishOn, h.Message, h.CreatedAt.UtcDateTime))
                    .ToList());
        }).ToList();
    }

    /// <summary>Открытые предложения, чей день успели занять или убрать из свободных: на эти условия согласиться уже нельзя.</summary>
    private async Task<HashSet<Guid>> StuckAsync(List<Pitch> list, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var open = list.Where(p => p.IsOpen(now) && p.PublishOn is not null).ToList();
        if (open.Count == 0)
        {
            return [];
        }

        var bloggerIds = open.Select(p => p.BloggerProfileId).Distinct().ToList();
        var channelIds = open.Select(p => p.ChannelId).Distinct().ToList();
        var days = open.Select(p => p.PublishOn!.Value).Distinct().ToList();
        var profiles = await db.BloggerProfiles.WithDays().Where(p => bloggerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
        var taken = await db.Orders.AsNoTracking().TakingSlot()
            .Where(o => channelIds.Contains(o.ChannelId) && days.Contains(o.PublishOn))
            .GroupBy(o => new { o.ChannelId, o.Format, o.PublishOn })
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => (g.Key.ChannelId, g.Key.Format, g.Key.PublishOn), g => g.Count, cancellationToken);

        return open.Where(p =>
            {
                var day = p.PublishOn!.Value;
                var profile = profiles[p.BloggerProfileId];
                return !profile.IsFreeOn(p.ChannelId, day)
                    || taken.GetValueOrDefault((p.ChannelId, p.Format, day)) >= OrderSlots.DayLimit(profile, p.ChannelId, p.Format, day, ownTerms: true);
            })
            .Select(p => p.Id)
            .ToHashSet();
    }

    private static OfferSide Code(OrderSide side) => side == OrderSide.Company ? OfferSide.Company : OfferSide.Blogger;
}
