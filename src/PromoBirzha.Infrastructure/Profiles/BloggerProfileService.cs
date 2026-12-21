using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Profiles;

/// <summary>
/// Профиль блогера. Проверка владения встроена в запросы: профиль берётся по userId из токена,
/// площадка ищется только внутри этого профиля. Чужая площадка выглядит как несуществующая (404).
/// </summary>
internal sealed class BloggerProfileService(
    AppDbContext db,
    IOptions<MarketOptions> market,
    IOptions<PaymentsOptions> payments,
    TimeProvider time) : IBloggerProfileService
{
    private MarketOptions Market => market.Value;

    public async Task<Result<OwnBloggerProfileResponse>> GetOwnAsync(Guid userId, CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: false, cancellationToken);
        return profile is null
            ? Result.Failure<OwnBloggerProfileResponse>(ProfileErrors.ProfileNotFound)
            : Result.Success(await ToOwnAsync(profile, cancellationToken));
    }

    public async Task<Result<OwnBloggerProfileResponse>> SaveAsync(Guid userId, SaveBloggerProfileRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var displayName = ProfileValidation.Text(errors, "displayName", request.DisplayName, BloggerProfile.DisplayNameMaxLength, required: true, minLength: 2);
        var niche = ProfileValidation.Text(errors, "niche", request.Niche, BloggerProfile.NicheMaxLength, required: true, minLength: 2);
        var city = ProfileValidation.Text(errors, "city", request.City, BloggerProfile.CityMaxLength, required: false);
        var about = ProfileValidation.Text(errors, "about", request.About, BloggerProfile.AboutMaxLength, required: false);
        var phone = ProfileValidation.UzPhone(errors, "phone", request.Phone);
        var topics = ValidateTopics(errors, request.Topics);
        var languages = ValidateLanguages(errors, request.Languages);
        var story = ValidateStory(errors, request.Story);
        if (errors.HasErrors)
        {
            return Result.Failure<OwnBloggerProfileResponse>(errors.ToError());
        }

        var now = time.GetUtcNow();
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        if (profile is null)
        {
            profile = BloggerProfile.Create(userId, now);
            db.BloggerProfiles.Add(profile);
        }
        else
        {
            ExpectVersion(profile, request.Version);
        }

        profile.UpdateDetails(displayName!, niche!, city, about, now, phone);

        // Блоки «О себе» и языки (ADR 0029): не переданы — не меняются (старые клиенты).
        if (story is { } blocks)
        {
            profile.UpdateStory(blocks.Audience, blocks.Brands, blocks.NotAdvertising, blocks.WorkStyle, now);
        }

        if (languages is not null && profile.SetLanguages(languages, now) is { IsFailure: true } badLanguages)
        {
            return Result.Failure<OwnBloggerProfileResponse>(badLanguages.Error);
        }

        if (topics is not null)
        {
            // Список уже проверен выше, домен проверяет то же самое ещё раз.
            var set = profile.SetTopics(topics, now);
            if (set.IsFailure)
            {
                return Result.Failure<OwnBloggerProfileResponse>(set.Error);
            }
        }

        return await SaveAndMapAsync(profile, cancellationToken);
    }

    /// <summary>Языки контента: null — не меняем; иначе известные и без повторов (пустой список — «не указано»).</summary>
    private static List<ContentLanguage>? ValidateLanguages(FieldErrors errors, IReadOnlyList<ContentLanguageCode>? codes)
    {
        if (codes is null)
        {
            return null;
        }

        var languages = codes.Select(c => (ContentLanguage)(int)c).ToList();
        if (languages.Distinct().Count() != languages.Count || !languages.TrueForAll(l => Enum.IsDefined(l)))
        {
            errors.Add("languages", "Выберите языки из списка, каждый один раз.");
            return null;
        }

        return languages;
    }

    /// <summary>Блоки «О себе»: null — не меняем; пустые строки — блок убрать.</summary>
    private static ProfileStoryDto? ValidateStory(FieldErrors errors, ProfileStoryDto? story)
    {
        if (story is null)
        {
            return null;
        }

        return new ProfileStoryDto(
            ProfileValidation.Text(errors, "story.audience", story.Audience, BloggerProfile.StoryLongMaxLength, required: false),
            ProfileValidation.Text(errors, "story.brands", story.Brands, BloggerProfile.StoryShortMaxLength, required: false),
            ProfileValidation.Text(errors, "story.notAdvertising", story.NotAdvertising, BloggerProfile.StoryShortMaxLength, required: false),
            ProfileValidation.Text(errors, "story.workStyle", story.WorkStyle, BloggerProfile.StoryLongMaxLength, required: false));
    }

    /// <summary>
    /// Тематики анкеты: null — не меняем (старый клиент не присылает поле). Иначе 1–3 известные, без повторов.
    /// </summary>
    private static List<BloggerTopic>? ValidateTopics(FieldErrors errors, IReadOnlyList<TopicCode>? codes)
    {
        if (codes is null)
        {
            return null;
        }

        var topics = codes.Select(c => c.ToDomain()).Distinct().ToList();
        if (topics.Count == 0 || topics.Count > BloggerProfile.MaxTopics || !topics.TrueForAll(t => Enum.IsDefined(t)))
        {
            errors.Add("topics", $"Выберите от 1 до {BloggerProfile.MaxTopics} тематик из списка.");
            return null;
        }

        return topics;
    }

    public async Task<Result<OwnChannelResponse>> AddChannelAsync(Guid userId, SaveChannelRequest request, CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<OwnChannelResponse>(ProfileErrors.ProfileNotFound);
        }

        var input = ValidateChannel(request);
        if (input.IsFailure)
        {
            return Result.Failure<OwnChannelResponse>(input.Error);
        }

        var (platform, handle, stats) = input.Value;
        var added = profile.AddChannel(platform, handle, stats, NewOwnershipCode(), time.GetUtcNow());
        if (added.IsFailure)
        {
            return Result.Failure<OwnChannelResponse>(added.Error);
        }

        // Новая площадка — новая строка: EF должен вставить её, а не искать для обновления.
        db.Entry(added.Value).State = EntityState.Added;
        return await SaveChannelAsync(profile, added.Value.Id, cancellationToken);
    }

    public async Task<Result<OwnChannelResponse>> UpdateChannelAsync(
        Guid userId,
        Guid channelId,
        SaveChannelRequest request,
        CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        var channel = profile?.FindChannel(channelId);
        if (profile is null || channel is null)
        {
            return Result.Failure<OwnChannelResponse>(ProfileErrors.ChannelNotFound);
        }

        // Площадку не меняют: Telegram-канал не превращается в YouTube. Для этого — удалить и добавить.
        var input = ValidateChannel(request with { Platform = channel.Platform.ToCode() });
        if (input.IsFailure)
        {
            return Result.Failure<OwnChannelResponse>(input.Error);
        }

        var (_, handle, stats) = input.Value;
        var updated = profile.UpdateChannel(channelId, handle, stats, NewOwnershipCode(), time.GetUtcNow());
        return updated.IsFailure
            ? Result.Failure<OwnChannelResponse>(updated.Error)
            : await SaveChannelAsync(profile, channelId, cancellationToken);
    }

    public async Task<Result> RemoveChannelAsync(Guid userId, Guid channelId, CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        if (profile is null)
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        var removed = profile.RemoveChannel(channelId, time.GetUtcNow());
        if (removed.IsFailure)
        {
            return removed;
        }

        var saved = await TrySaveAsync(cancellationToken);
        return saved;
    }

    public async Task<Result<OwnBloggerProfileResponse>> SetPrimaryChannelAsync(
        Guid userId,
        SetPrimaryChannelRequest request,
        CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<OwnBloggerProfileResponse>(ProfileErrors.ChannelNotFound);
        }

        var chosen = profile.SetPrimaryChannel(request.ChannelId, time.GetUtcNow());
        return chosen.IsFailure
            ? Result.Failure<OwnBloggerProfileResponse>(chosen.Error)
            : await SaveAndMapAsync(profile, cancellationToken);
    }

    public async Task<Result<OwnChannelResponse>> ReplacePricesAsync(
        Guid userId,
        Guid channelId,
        ReplacePricesRequest request,
        CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        if (profile?.FindChannel(channelId) is null)
        {
            return Result.Failure<OwnChannelResponse>(ProfileErrors.ChannelNotFound);
        }

        var items = request.Prices ?? [];
        var drafts = new List<PriceDraft>(items.Count);
        var errors = new FieldErrors();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item is null || !ProfileMapping.IsDefinedFormat(item.Format))
            {
                errors.Add($"prices[{i}].format", "Выберите формат.");
                continue;
            }

            var money = item.Price is null ? Result.Failure<Money>(MoneyErrors.InvalidAmount) : item.Price.ToMoney();
            if (money.IsFailure)
            {
                errors.Add($"prices[{i}].price", money.Error.Message);
                continue;
            }

            Money? cash = null;
            if (item.Cash is not null)
            {
                var parsed = item.Cash.ToMoney();
                if (parsed.IsFailure)
                {
                    errors.Add($"prices[{i}].cash", parsed.Error.Message);
                    continue;
                }

                cash = parsed.Value;
            }

            // Сбор платформы списывается из того, что пришло через сайт, поэтому через сайт должно оставаться не меньше сбора.
            var fee = payments.Value.PlatformFeeMinor(Market.GetCurrency());
            if (cash is { MinorUnits: > 0 } part && money.Value.MinorUnits - part.MinorUnits < Math.Max(fee, 1))
            {
                errors.Add(
                    $"prices[{i}].cash",
                    fee > 0
                        ? $"Через сайт должно оставаться не меньше {MoneyText.Format(fee, Market.Currency)} — из этой части берётся сбор платформы."
                        : "Наличными — меньше полной цены: часть должна идти через сайт.");
                continue;
            }

            drafts.Add(new PriceDraft(item.Format.ToDomain(), money.Value, item.PinHours, item.KeepDays, item.Note, cash, item.DailyLimit, item.ExampleUrl));
        }

        if (errors.HasErrors)
        {
            return Result.Failure<OwnChannelResponse>(errors.ToError());
        }

        var replaced = profile.ReplacePrices(channelId, drafts, Market.GetCurrency(), Market.AdsAllowed, time.GetUtcNow());
        return replaced.IsFailure
            ? Result.Failure<OwnChannelResponse>(replaced.Error)
            : await SaveChannelAsync(profile, channelId, cancellationToken);
    }

    public async Task<Result<OwnChannelResponse>> SetAudienceAsync(Guid userId, Guid channelId, SetAudienceRequest request, CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        var channel = profile?.Channels.FirstOrDefault(c => c.Id == channelId);
        if (profile is null || channel is null)
        {
            return Result.Failure<OwnChannelResponse>(profile is null ? ProfileErrors.ProfileNotFound : ProfileErrors.ChannelNotFound);
        }

        ChannelAudience? audience = null;
        if (request.Audience is { } dto)
        {
            var parsed = dto.ToDomain(channel.Platform);
            if (parsed.IsFailure)
            {
                return Result.Failure<OwnChannelResponse>(parsed.Error);
            }

            audience = parsed.Value;
        }

        channel.SetAudience(audience, time.GetUtcNow());
        return await SaveChannelAsync(profile, channelId, cancellationToken);
    }

    public async Task<Result<OwnChannelResponse>> ConfirmStatsActualAsync(Guid userId, Guid channelId, CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<OwnChannelResponse>(ProfileErrors.ChannelNotFound);
        }

        var confirmed = profile.ConfirmStatsActual(channelId, time.GetUtcNow());
        return confirmed.IsFailure
            ? Result.Failure<OwnChannelResponse>(confirmed.Error)
            : await SaveChannelAsync(profile, channelId, cancellationToken);
    }

    public async Task<Result<OwnChannelResponse>> RequestOwnershipCheckAsync(Guid userId, Guid channelId, CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<OwnChannelResponse>(ProfileErrors.ChannelNotFound);
        }

        var requested = profile.RequestOwnershipCheck(channelId, time.GetUtcNow());
        return requested.IsFailure
            ? Result.Failure<OwnChannelResponse>(requested.Error)
            : await SaveChannelAsync(profile, channelId, cancellationToken);
    }

    public async Task<Result<OwnBloggerProfileResponse>> ReplaceAvailabilityAsync(
        Guid userId,
        ReplaceAvailabilityRequest request,
        CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<OwnBloggerProfileResponse>(ProfileErrors.ProfileNotFound);
        }

        ExpectVersion(profile, request.Version);
        var now = time.GetUtcNow();
        var ranges = (request.Ranges ?? []).Select(r => new DateRange(r.From, r.To)).ToList();
        var replaced = profile.ReplaceAvailability(request.ChannelIds ?? [], ranges, ProfileValidation.Today(Market.DefaultTimeZone, now), now);
        return replaced.IsFailure
            ? Result.Failure<OwnBloggerProfileResponse>(replaced.Error)
            : await SaveAndMapAsync(profile, cancellationToken);
    }

    public async Task<Result<OwnBloggerProfileResponse>> SetDayLimitAsync(
        Guid userId,
        SetDayLimitRequest request,
        CancellationToken cancellationToken)
    {
        var profile = await LoadOwnAsync(userId, tracking: true, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<OwnBloggerProfileResponse>(ProfileErrors.ProfileNotFound);
        }

        if (!ProfileMapping.IsDefinedFormat(request.Format))
        {
            return Result.Failure<OwnBloggerProfileResponse>(ProfileErrors.DayLimitNoPrice);
        }

        ExpectVersion(profile, request.Version);
        var now = time.GetUtcNow();
        var set = profile.SetDayLimit(
            request.ChannelId,
            request.Format.ToDomain(),
            (request.Days ?? []).ToList(),
            request.DailyLimit,
            ProfileValidation.Today(Market.DefaultTimeZone, now),
            now);
        return set.IsFailure
            ? Result.Failure<OwnBloggerProfileResponse>(set.Error)
            : await SaveAndMapAsync(profile, cancellationToken);
    }

    public async Task<Result<PublicBloggerProfileResponse>> GetPublicAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var profile = await Query(tracking: false).FirstOrDefaultAsync(p => p.Id == profileId, cancellationToken);

        // Профиль удалённого аккаунта не показываем: по старой ссылке — «не найден».
        if (profile is null || await db.Users.AnyAsync(u => u.Id == profile.UserId && u.DeletedAt != null, cancellationToken))
        {
            return Result.Failure<PublicBloggerProfileResponse>(ProfileErrors.ProfileNotFound);
        }

        var trust = await Reviews.TrustQueries.ForBloggerAsync(db, profile.Id, cancellationToken);
        var latest = await Reviews.TrustQueries.LatestForBloggerAsync(db, profile.Id, 3, cancellationToken);
        var today = ProfileValidation.Today(Market.DefaultTimeZone, time.GetUtcNow());

        // Занятые места по площадке, формату и дню — компания видит «свободно 2 из 3» (ADR 0023).
        var booked = await Orders.OrderSlots.TakingSlot(db.Orders.AsNoTracking())
            .Where(o => o.BloggerProfileId == profile.Id && o.PublishOn >= today)
            .GroupBy(o => new { o.ChannelId, o.Format, o.PublishOn })
            .Select(g => new { g.Key.ChannelId, g.Key.Format, g.Key.PublishOn, Taken = g.Count() })
            .ToListAsync(cancellationToken);
        var slots = booked
            .Select(b => new BookedSlotsDto(b.ChannelId, b.Format.ToCode(), b.PublishOn, b.Taken))
            .OrderBy(b => b.Day)
            .ToList();
        // Портфолио (ADR 0029): работы из сделок — первыми, затем свежие.
        var portfolio = await db.PortfolioItems.AsNoTracking()
            .Where(p => p.ProfileId == profile.Id)
            .OrderByDescending(p => p.OrderId != null)
            .ThenByDescending(p => p.CreatedAt)
            .ToListAsync(cancellationToken);
        return Result.Success(profile.ToPublic(Market, today, trust, latest, slots) with
        {
            Portfolio = portfolio.Select(p => p.ToResponse()).ToList(),
        });
    }

    public MarketResponse GetMarket() => new(
        Market.Code,
        Market.Currency,
        Enum.GetValues<Platform>()
            .Select(p => new PlatformResponse(
                p.ToCode(),
                p.ToString(),
                Market.AdsAllowed(p),
                PlatformRules.FormatsFor(p).Select(f => f.ToCode()).ToList()))
            .ToList());

    /// <summary>Код для описания аккаунта: «PB-K7M2PX». Без похожих символов (0/O, 1/I), чтобы модератор не ошибся.</summary>
    private static string NewOwnershipCode() => "PB-" + RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 6);

    private static Result<(Platform Platform, string Handle, ChannelStats Stats)> ValidateChannel(SaveChannelRequest request)
    {
        var errors = new FieldErrors();
        if (!ProfileMapping.IsDefinedPlatform(request.Platform))
        {
            errors.Add("platform", "Выберите площадку.");
            return Result.Failure<(Platform, string, ChannelStats)>(errors.ToError());
        }

        var platform = request.Platform.ToDomain();
        var handle = PlatformRules.NormalizeHandle(platform, request.Handle);
        if (handle is null)
        {
            errors.Add("handle", PlatformRules.DescribeHandleProblem(platform, request.Handle) ?? "Проверьте адрес аккаунта.");
        }

        var stats = ChannelStats.Create(request.Subscribers, request.AverageViews, request.StatsPeriodDays, request.StatsPostsCount);
        if (stats.IsFailure)
        {
            var field = stats.Error.Code switch
            {
                "channel.subscribers_invalid" => "subscribers",
                "channel.views_invalid" => "averageViews",
                _ => "statsPeriodDays",
            };
            errors.Add(field, stats.Error.Message);
        }

        return errors.HasErrors
            ? Result.Failure<(Platform, string, ChannelStats)>(errors.ToError())
            : Result.Success((platform, handle!, stats.Value));
    }

    private IQueryable<BloggerProfile> Query(bool tracking)
    {
        var query = db.BloggerProfiles
            .Include(p => p.Channels).ThenInclude(c => c.Prices)
            .Include(p => p.Availability)
            .Include(p => p.DayLimits)
            .AsSplitQuery();
        return tracking ? query : query.AsNoTracking();
    }

    private Task<BloggerProfile?> LoadOwnAsync(Guid userId, bool tracking, CancellationToken cancellationToken) =>
        Query(tracking).FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

    /// <summary>Версия от клиента становится условием UPDATE: если строку уже поменяли, сохранение вернёт 409.</summary>
    private void ExpectVersion(BloggerProfile profile, uint? version)
    {
        if (version is { } expected)
        {
            db.Entry(profile).Property(p => p.Version).OriginalValue = expected;
        }
    }

    private Task<OwnBloggerProfileResponse> ToOwnAsync(BloggerProfile profile, CancellationToken cancellationToken) =>
        profile.ToOwnAsync(db, Market, ProfileValidation.Today(Market.DefaultTimeZone, time.GetUtcNow()), cancellationToken);

    private async Task<Result<OwnBloggerProfileResponse>> SaveAndMapAsync(BloggerProfile profile, CancellationToken cancellationToken)
    {
        var saved = await TrySaveAsync(cancellationToken);
        return saved.IsFailure ? Result.Failure<OwnBloggerProfileResponse>(saved.Error) : Result.Success(await ToOwnAsync(profile, cancellationToken));
    }

    private async Task<Result<OwnChannelResponse>> SaveChannelAsync(BloggerProfile profile, Guid channelId, CancellationToken cancellationToken)
    {
        var saved = await TrySaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return Result.Failure<OwnChannelResponse>(saved.Error);
        }

        var reviews = await StatsReviewService.LatestByChannelAsync(db, [channelId], cancellationToken);
        var today = ProfileValidation.Today(Market.DefaultTimeZone, time.GetUtcNow());
        return Result.Success(profile.FindChannel(channelId)!.ToOwn(
            Market, reviews.GetValueOrDefault(channelId), profile.UpcomingDayLimits(today), profile.UpcomingAvailability(channelId, today)));
    }

    private async Task<Result> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(ProfileErrors.VersionConflict);
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Два первых сохранения профиля одновременно: второе уже не «создание».
            return Result.Failure(ProfileErrors.VersionConflict);
        }
    }
}
